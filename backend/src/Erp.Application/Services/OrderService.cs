using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using Erp.Application.Common.Approvals;
using Erp.Application.Common.Caching;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.Common.Options;
using Erp.Application.Common.Sales;
using Erp.Application.DTOs.Sales;
using Erp.Application.Interfaces;
using Erp.Domain.Approvals;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Application.Services;

public class OrderService : IOrderService
{
    private static readonly Dictionary<string, Expression<Func<Order, object>>> Sortable = new()
    {
        ["ordernumber"] = o => o.OrderNumber,
        ["createdat"] = o => o.CreatedAt,
        ["total"] = o => o.Total
    };

    private readonly IUnitOfWork _uow;
    private readonly IMessageBus _bus;
    private readonly ICacheService _cache;
    private readonly IApprovalService _approvals;
    private readonly ICurrentUserService _currentUser;
    private readonly IOrderNumberGenerator _numbers;
    private readonly IOrderAccessPolicy _access;
    private readonly IOrderRealtimeNotifier _realtime;
    private readonly ApprovalOptions _approvalOptions;
    private readonly TimeProvider _clock;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        IUnitOfWork uow, IMessageBus bus, ICacheService cache, IApprovalService approvals,
        ICurrentUserService currentUser, IOrderNumberGenerator numbers, IOrderAccessPolicy access,
        IOrderRealtimeNotifier realtime, IOptions<ApprovalOptions> approvalOptions,
        TimeProvider clock, ILogger<OrderService> logger)
    {
        _uow = uow;
        _bus = bus;
        _cache = cache;
        _approvals = approvals;
        _currentUser = currentUser;
        _numbers = numbers;
        _access = access;
        _realtime = realtime;
        _approvalOptions = approvalOptions.Value;
        _clock = clock;
        _logger = logger;
    }

    public async Task<PagedResult<OrderDto>> GetPagedAsync(OrderQuery query, CancellationToken ct = default)
    {
        IQueryable<Order> orders = _uow.Repository<Order>().Query()
            .AsNoTracking()
            .Include(o => o.Customer)
            .Include(o => o.Branch)
            .Include(o => o.Warehouse)
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .Include(o => o.Payments);

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!Enum.TryParse<OrderStatus>(query.Status, ignoreCase: true, out var status))
                throw new ValidationAppException(new Dictionary<string, string[]>
                {
                    [nameof(query.Status)] = new[] { $"Unknown order status '{query.Status}'." }
                });

            orders = orders.Where(o => o.Status == status);
        }

        if (query.BranchId.HasValue) orders = orders.Where(o => o.BranchId == query.BranchId.Value);
        if (query.CustomerId.HasValue) orders = orders.Where(o => o.CustomerId == query.CustomerId.Value);
        if (query.From.HasValue) orders = orders.Where(o => o.CreatedAt >= query.From.Value);
        if (query.To.HasValue) orders = orders.Where(o => o.CreatedAt <= query.To.Value);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            orders = orders.Where(o =>
                o.OrderNumber.ToLower().Contains(term) || o.Customer!.Name.ToLower().Contains(term));
        }

        // The list and the record have to agree, so the filter goes on the query itself, before the sort and
        // the page: a scope applied after paging would hand out a page of somebody else's orders and a total
        // that counts the whole company.
        switch (await _access.ListScopeAsync(ct))
        {
            case OrderListScope.Branch:
                // A branch manager's list is their branch, the same rule the write path enforces, so opening
                // another branch's order by direct URL is refused for the same reason the row is not listed.
                var callerBranchId = await _access.CallerBranchIdAsync(ct);
                if (callerBranchId is { } branchId)
                    orders = orders.Where(o => o.BranchId == branchId);
                else if (_currentUser.UserId is { } callerId)
                    orders = orders.Where(o => o.CreatedBy == callerId);
                break;

            case OrderListScope.Own:
                // A salesperson's list is the orders they raised. Same ownership test the write path uses.
                if (_currentUser.UserId is { } ownId)
                    orders = orders.Where(o => o.CreatedBy == ownId);
                else
                    orders = orders.Where(_ => false);
                break;
        }

        orders = orders.ApplySort(query, Sortable, o => o.CreatedAt);
        var page = await orders.ToPagedResultAsync(query, ToDto, ct);
        return await WithCreatorNamesAsync(page, ct);
    }

    public async Task<OrderDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var order = await LoadAsync(id, tracking: false, ct) ?? throw new NotFoundException("Order", id);
        await EnsureVisibleAsync(order, ct);
        var dto = ToDto(order);
        return dto with { CreatedByName = await CreatorNameAsync(dto.CreatedBy, ct) };
    }

    /// <summary>
    /// The read-side twin of the write rule: a branch manager may open only their own branch's orders, so a
    /// direct link to another branch's order answers 403 instead of quietly serving it.
    /// </summary>
    private async Task EnsureVisibleAsync(Order order, CancellationToken ct)
    {
        if (await _access.ScopeAsync(ct) != OrderScope.Branch) return;

        var branchId = await _access.CallerBranchIdAsync(ct);
        var visible = branchId is { } id
            ? order.BranchId == id
            : order.CreatedBy == _currentUser.UserId;

        if (!visible)
            throw new ForbiddenException(OrderRefusals.OutOfBranch, OrderRefusals.OutOfBranchCode);
    }

    public async Task<OrderDto> CreateAsync(CreateOrderRequest request, CancellationToken ct = default)
    {
        if (request.Items is null || request.Items.Count == 0)
            throw Validation(nameof(request.Items), "An order needs at least one item.");

        var customer = await _uow.Repository<Customer>().GetByIdAsync(request.CustomerId, ct)
                       ?? throw Validation(nameof(request.CustomerId), "The customer does not exist.");

        var branch = await _uow.Repository<Branch>().GetByIdAsync(request.BranchId, ct)
                     ?? throw Validation(nameof(request.BranchId), "The branch does not exist.");

        var warehouse = await ResolveWarehouseAsync(branch.Id, request.WarehouseId, ct);

        var productIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _uow.Repository<Product>().Query()
            .Where(p => productIds.Contains(p.Id))
            .ToListAsync(ct);

        var order = new Order
        {
            CustomerId = customer.Id,
            Customer = customer,
            BranchId = branch.Id,
            Branch = branch,
            WarehouseId = warehouse.Id,
            Warehouse = warehouse,
            OrderNumber = await _numbers.NextAsync(ct),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
        };

        foreach (var line in request.Items)
        {
            var product = products.FirstOrDefault(p => p.Id == line.ProductId)
                          ?? throw Validation(nameof(request.Items), $"Product {line.ProductId} does not exist.");

            if (!product.IsActive)
                throw new DomainException($"Product {product.Sku} is not active.", "product_inactive");

            order.AddItem(product.Id, line.Quantity, line.UnitPrice ?? product.UnitPrice);
        }

        if (request.Discount.HasValue) order.ApplyDiscount(request.Discount.Value);
        if (request.Tax.HasValue) order.ApplyTax(request.Tax.Value);

        await _uow.Repository<Order>().AddAsync(order, ct);
        await _uow.SaveChangesAsync(ct);

        await _bus.PublishAsync(new OrderCreatedEvent(Guid.NewGuid(), order.Id, order.OrderNumber,
            order.BranchId, order.CustomerId, order.Total, _clock.GetUtcNow().UtcDateTime),
            RoutingKeys.OrderCreated, ct);

        _logger.LogInformation("Order {Number} created with {Lines} line(s), total {Total}",
            order.OrderNumber, order.Items.Count, order.Total);

        await ApplyCeilingAsync(order, ct);

        var created = await GetByIdAsync(order.Id, ct);
        await NotifyAsync(created, previousStatus: null, change: "created", reasonCode: "order.created", ct);
        return created;
    }

    /// <summary>
    /// Edits a draft order: customer, fulfilment, lines, discount, tax and notes, in one call.
    ///
    /// Why it is not a plain row update: an order that has been confirmed has already issued stock and may
    /// have taken money, so changing it in place would leave the stock ledger and the payments describing a
    /// sale that no longer exists. Past draft, the honest operations are cancel and return, and that is what
    /// the refusal says. While it is a draft nothing has moved yet, so a full replace is safe - and the
    /// ceiling is re-evaluated, because an edit can push an order over the limit its creator may commit to.
    /// </summary>
    public async Task<OrderDto> UpdateAsync(Guid id, UpdateOrderRequest request, CancellationToken ct = default)
    {
        if (request.Items is null || request.Items.Count == 0)
            throw Validation(nameof(request.Items), "An order needs at least one item.");

        var customer = await _uow.Repository<Customer>().GetByIdAsync(request.CustomerId, ct)
                       ?? throw Validation(nameof(request.CustomerId), "The customer does not exist.");

        var branch = await _uow.Repository<Branch>().GetByIdAsync(request.BranchId, ct)
                     ?? throw Validation(nameof(request.BranchId), "The branch does not exist.");

        var warehouse = await ResolveWarehouseAsync(branch.Id, request.WarehouseId, ct);

        var productIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _uow.Repository<Product>().Query()
            .Where(p => productIds.Contains(p.Id))
            .ToListAsync(ct);

        Guid orderId = id;

        await _uow.ExecuteInTransactionAsync(async token =>
        {
            var order = await LoadAsync(orderId, tracking: true, token) ?? throw new NotFoundException("Order", orderId);

            await _access.EnsureCanModifyAsync(order, token);
            if (!order.IsEditable)
                throw new DomainException(OrderRefusals.NotEditable, OrderRefusals.NotEditableCode);

            order.SetCustomer(customer.Id);
            order.SetFulfilment(branch.Id, warehouse.Id);

            var existing = order.Items.ToList();
            var keptIds = request.Items.Where(line => line.Id.HasValue).Select(line => line.Id!.Value).ToHashSet();

            foreach (var line in request.Items)
            {
                if (line.Id is { } lineId)
                {
                    if (existing.All(item => item.Id != lineId))
                        throw Validation(nameof(request.Items), "That line is not on this order.");

                    var current = existing.First(item => item.Id == lineId);
                    order.UpdateItem(lineId, line.Quantity, line.UnitPrice ?? current.UnitPrice);
                    continue;
                }

                var product = products.FirstOrDefault(p => p.Id == line.ProductId)
                              ?? throw Validation(nameof(request.Items), $"Product {line.ProductId} does not exist.");

                if (!product.IsActive)
                    throw new DomainException($"Product {product.Sku} is not active.", "product_inactive");

                // Added explicitly: a new entity discovered through the tracked collection would be taken
                // for an existing row (its key is already set) and turned into an UPDATE of a row that is
                // not there yet.
                var added = order.AddItem(product.Id, line.Quantity, line.UnitPrice ?? product.UnitPrice);
                await _uow.Repository<OrderItem>().AddAsync(added, token);
            }

            // A line the request no longer carries is removed. Removing it from the tracked collection makes
            // the context delete it, which the context turns into a soft delete with an audit row, so the
            // line that disappeared is still readable afterwards.
            foreach (var removed in existing.Where(item => !keptIds.Contains(item.Id)).ToList())
                order.RemoveItem(removed.Id);

            // Replace, not merge: an edit form submits the whole order, so an absent discount is a cleared
            // discount rather than "leave whatever was there".
            order.ApplyDiscount(request.Discount ?? 0m);
            order.ApplyTax(request.Tax ?? 0m);
            order.SetNotes(request.Notes);

            await _uow.SaveChangesAsync(token);
        }, ct);

        // After the save, so a request raised here is newer than the order it is about and a request raised
        // before the edit counts as stale.
        var tracked = await LoadAsync(orderId, tracking: true, ct) ?? throw new NotFoundException("Order", orderId);
        await ApplyCeilingAsync(tracked, ct);

        var updated = await GetByIdAsync(orderId, ct);
        await NotifyAsync(updated, previousStatus: updated.Status, change: "updated", reasonCode: "order.updated", ct);

        _logger.LogInformation("Order {Number} edited: {Lines} line(s), total {Total}",
            updated.OrderNumber, updated.Items.Count, updated.Total);

        return updated;
    }

    /// <summary>
    /// Removes a draft order: a soft delete, so the row stays in the table and its whole history - every
    /// edit and the delete itself, with before and after values - stays readable in the audit trail.
    ///
    /// What it refuses, and why: an order that has left draft has issued stock and may carry payments, so
    /// deleting it would orphan both. Cancelling is the operation that puts stock back and keeps the money
    /// reconciled. The stock check is made against the movements themselves rather than the status, so an
    /// order whose stock moved while it still looks like a draft cannot slip through either.
    /// </summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        string orderNumber = string.Empty;
        OrderDto? snapshot = null;

        await _uow.ExecuteInTransactionAsync(async token =>
        {
            var order = await LoadAsync(id, tracking: true, token) ?? throw new NotFoundException("Order", id);

            await _access.EnsureCanModifyAsync(order, token);
            if (!order.IsEditable)
                throw new DomainException(OrderRefusals.NotDeletable, OrderRefusals.NotDeletableCode);

            orderNumber = order.OrderNumber;
            snapshot = ToDto(order);

            var stockMoved = await _uow.Repository<StockMovement>().ExistsAsync(
                m => m.Reference == order.OrderNumber, token);
            if (stockMoved)
                throw new DomainException(OrderRefusals.StockIssued, OrderRefusals.StockIssuedCode);

            if (order.Payments.Any(p => p.Status == PaymentStatus.Completed))
                throw new DomainException(OrderRefusals.PaymentsRecorded, OrderRefusals.PaymentsRecordedCode);

            foreach (var item in order.Items.ToList())
                _uow.Repository<OrderItem>().Remove(item);

            _uow.Repository<Order>().Remove(order);
            await _uow.SaveChangesAsync(token);
        }, ct);

        if (snapshot is not null)
            await NotifyAsync(snapshot, previousStatus: snapshot.Status, change: "deleted",
                reasonCode: "order.deleted", ct);

        _logger.LogInformation("Order {Number} deleted (soft) and its lines removed", orderNumber);
    }

    /// <summary>
    /// The ceiling rule, in one place: the limit comes from the acting user's role, not from one number for
    /// everybody. Inside it the order goes through with no request at all; above it the order is queued for
    /// the lowest rung of the ladder that can still cover it, and the rung is frozen on the request so only
    /// that level or above can decide it.
    /// </summary>
    private async Task ApplyCeilingAsync(Order order, CancellationToken ct)
    {
        var actorId = _currentUser.UserId;
        var discountPercent = order.SubTotal > 0 ? order.Discount / order.SubTotal * 100m : 0m;

        // No signed-in user means no ceiling to read; the configured threshold stands in, exactly as it did
        // before ceilings existed, and a request that would be needed still demands an actor.
        var ceiling = actorId is null
            ? new ApprovalCeiling("this account's role", 0, _approvalOptions.DiscountThresholdPercent, null)
            : await ApprovalPolicyReader.CeilingForUserAsync(_uow, actorId.Value, _approvalOptions, ct);

        var ladder = await ApprovalPolicyReader.LadderAsync(_uow, ct);
        var requirement = ApprovalPolicy.Evaluate(ceiling, discountPercent, order.Total, ladder);

        if (!requirement.RequiresApproval) return;

        if (actorId is null)
            throw new DomainException(
                "An order above this account's ceiling needs an authenticated user.", "no_actor");

        var action = requirement.DiscountExceeded ? "order.discount" : "order.total";
        var reasonCode = requirement.DiscountExceeded ? "order.discount.over_ceiling" : "order.total.over_ceiling";

        // No generated sentence in comments: the reason code and its facts let the interface say it in the
        // reader's language, and the numbers stay numbers.
        await _approvals.RequestAsync(nameof(Order), order.Id, action,
            JsonSerializer.Serialize(new
            {
                order.Discount,
                DiscountPercent = Math.Round(discountPercent, 2),
                OrderTotal = order.Total,
                requirement.RequiredApprovalLevel
            }),
            null,
            actorId.Value, requirement,
            new ApprovalDetails(reasonCode, new Dictionary<string, string?>
            {
                ["orderNumber"] = order.OrderNumber,
                ["discount"] = order.Discount.ToString("0.00", CultureInfo.InvariantCulture),
                ["discountPercent"] = Math.Round(discountPercent, 2).ToString("0.##", CultureInfo.InvariantCulture),
                ["orderTotal"] = order.Total.ToString("0.00", CultureInfo.InvariantCulture),
                ["maxDiscountPercent"] = ceiling.MaxDiscountPercent?.ToString("0.##", CultureInfo.InvariantCulture),
                ["maxOrderTotal"] = ceiling.MaxOrderTotal?.ToString("0.00", CultureInfo.InvariantCulture),
                ["roleName"] = ceiling.Label,
                ["requiredApprovalLevel"] = requirement.RequiredApprovalLevel.ToString(CultureInfo.InvariantCulture)
            }),
            ct);

        _logger.LogInformation(
            "Order {Number} ({Total:0.00}, discount {DiscountPercent:0.##}%) queued as {Action} for approval level {Level}",
            order.OrderNumber, order.Total, discountPercent, action, requirement.RequiredApprovalLevel);
    }

    public async Task<OrderDto> ConfirmAsync(Guid id, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        string orderNumber = string.Empty;
        Guid branchId = Guid.Empty;
        Guid warehouseId = Guid.Empty;
        OrderStatus previousStatus = OrderStatus.Draft;

        await _uow.ExecuteInTransactionAsync(async token =>
        {
            var order = await LoadAsync(id, tracking: true, token) ?? throw new NotFoundException("Order", id);
            orderNumber = order.OrderNumber;
            branchId = order.BranchId;
            warehouseId = order.WarehouseId;
            previousStatus = order.Status;

            var approvals = _uow.Repository<ApprovalRequest>();

            // A ceiling decision is about the figures it was raised for, not about the order forever. Once the
            // order has been edited so that its discount or total no longer match the request, that request -
            // waiting or rejected - is about an order that no longer exists: it neither blocks nor forbids
            // this confirmation. Without that, correcting a rejected order would leave it permanently
            // unconfirmable, which is the opposite of what the rejection asked for.
            var ceilingRequests = await approvals.Query()
                .Where(a => a.EntityType == nameof(Order) && a.EntityId == order.Id
                            && (a.Action == "order.discount" || a.Action == "order.total")
                            && (a.Status == ApprovalStatus.Pending || a.Status == ApprovalStatus.Rejected))
                .ToListAsync(token);

            var current = ceilingRequests
                .Where(a => IsAboutCurrentFigures(a.PayloadJson, order))
                .ToList();

            if (current.Any(a => a.Status == ApprovalStatus.Pending))
                throw new ConflictException("This order has an approval request pending and cannot be confirmed yet.");

            if (current.Any(a => a.Status == ApprovalStatus.Rejected))
                throw new ConflictException(
                    "An approval for this order was rejected, so it cannot be confirmed as it stands. "
                    + "Change the order or cancel it.");

            order.Confirm(now);

            foreach (var item in order.Items)
            {
                var stock = await _uow.Repository<StockItem>().Query()
                    .FirstOrDefaultAsync(s => s.ProductId == item.ProductId && s.WarehouseId == order.WarehouseId, token)
                    ?? throw new DomainException(
                        $"No stock record for {item.Product?.Sku} in the fulfilment warehouse.", "insufficient_stock");

                stock.ApplyDelta(-item.Quantity);
                _uow.Repository<StockItem>().Update(stock);

                await _uow.Repository<StockMovement>().AddAsync(new StockMovement
                {
                    ProductId = item.ProductId,
                    WarehouseId = order.WarehouseId,
                    Quantity = -item.Quantity,
                    Type = StockMovementType.Issue,
                    Reference = order.OrderNumber,
                    Notes = "Order confirmed",
                    OccurredAt = now
                }, token);
            }

            _uow.Repository<Order>().Update(order);
            await _uow.SaveChangesAsync(token);
        }, ct);

        await _cache.RemoveAsync(CacheKeys.StockByWarehouse(warehouseId), ct);
        await _bus.PublishAsync(new OrderStatusChangedEvent(Guid.NewGuid(), id, orderNumber,
            OrderStatus.Confirmed.ToString(), branchId, now), RoutingKeys.OrderStatusChanged, ct);

        _logger.LogInformation("Order {Number} confirmed and stock issued", orderNumber);

        var confirmed = await GetByIdAsync(id, ct);
        await NotifyAsync(confirmed, previousStatus.ToString(), change: "status",
            reasonCode: "order.status.changed", ct);
        return confirmed;
    }

    public async Task<OrderCancelResult> CancelAsync(Guid id, CancelOrderRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new ValidationAppException(new Dictionary<string, string[]>
            {
                ["reason"] = new[] { "A cancellation reason is required." }
            });

        var order = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Order", id);
        var now = _clock.GetUtcNow().UtcDateTime;
        var previousStatus = order.Status;

        // Cancelling after the stock has left the warehouse is a business decision, not a click.
        if (_approvalOptions.CancelAfterConfirmationRequiresApproval &&
            order.Status is OrderStatus.Confirmed or OrderStatus.Paid)
        {
            var reason = request.Reason.Trim();

            var approval = await _approvals.RequestAsync(nameof(Order), order.Id, "order.cancel",
                JsonSerializer.Serialize(new OrderCancellationPayload(reason)),
                // The person's own words, unchanged: nothing generated around them.
                reason,
                _currentUser.UserId ?? throw new DomainException("A cancellation needs an authenticated user.", "no_actor"),
                ApprovalRequirement.NotRequired,
                new ApprovalDetails("order.cancel.after_confirmation", new Dictionary<string, string?>
                {
                    ["orderNumber"] = order.OrderNumber,
                    ["orderStatus"] = order.Status.ToString()
                }),
                ct);

            _logger.LogInformation("Cancellation of order {Number} queued for approval", order.OrderNumber);
            return new OrderCancelResult(false, ToDto(order), approval);
        }

        await _uow.ExecuteInTransactionAsync(async token =>
        {
            var tracked = await LoadAsync(id, tracking: true, token) ?? throw new NotFoundException("Order", id);
            var needsRestock = tracked.Status is OrderStatus.Confirmed or OrderStatus.Paid;

            tracked.Cancel(request.Reason, now);

            if (needsRestock)
            {
                foreach (var item in tracked.Items)
                {
                    var stock = await _uow.Repository<StockItem>().Query()
                        .FirstOrDefaultAsync(s => s.ProductId == item.ProductId && s.WarehouseId == tracked.WarehouseId, token);

                    if (stock is null)
                    {
                        stock = new StockItem { ProductId = item.ProductId, WarehouseId = tracked.WarehouseId, Quantity = 0 };
                        await _uow.Repository<StockItem>().AddAsync(stock, token);
                    }

                    stock.ApplyDelta(item.Quantity);
                    _uow.Repository<StockItem>().Update(stock);

                    await _uow.Repository<StockMovement>().AddAsync(new StockMovement
                    {
                        ProductId = item.ProductId,
                        WarehouseId = tracked.WarehouseId,
                        Quantity = item.Quantity,
                        Type = StockMovementType.Return,
                        Reference = tracked.OrderNumber,
                        Notes = "Order cancelled",
                        OccurredAt = now
                    }, token);
                }

                await _cache.RemoveAsync(CacheKeys.StockByWarehouse(tracked.WarehouseId), ct);
            }

            _uow.Repository<Order>().Update(tracked);
            await _uow.SaveChangesAsync(token);
        }, ct);

        await _bus.PublishAsync(new OrderStatusChangedEvent(Guid.NewGuid(), id, order.OrderNumber,
            OrderStatus.Cancelled.ToString(), order.BranchId, now), RoutingKeys.OrderStatusChanged, ct);

        _logger.LogInformation("Order {Number} cancelled", order.OrderNumber);

        var cancelled = await GetByIdAsync(id, ct);
        await NotifyAsync(cancelled, previousStatus.ToString(), change: "status",
            reasonCode: "order.status.changed", ct);
        return new OrderCancelResult(true, cancelled, null);
    }

    public Task<OrderDto> ShipAsync(Guid id, CancellationToken ct = default) => TransitionAsync(id, OrderStatus.Shipped, ct);

    public Task<OrderDto> CompleteAsync(Guid id, CancellationToken ct = default) => TransitionAsync(id, OrderStatus.Completed, ct);

    private async Task<OrderDto> TransitionAsync(Guid id, OrderStatus target, CancellationToken ct)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var order = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Order", id);
        var previousStatus = order.Status;

        switch (target)
        {
            case OrderStatus.Shipped: order.Ship(); break;
            case OrderStatus.Completed: order.Complete(now); break;
            default: order.Transition(target); break;
        }

        _uow.Repository<Order>().Update(order);
        await _uow.SaveChangesAsync(ct);

        await _bus.PublishAsync(new OrderStatusChangedEvent(Guid.NewGuid(), order.Id, order.OrderNumber,
            order.Status.ToString(), order.BranchId, now), RoutingKeys.OrderStatusChanged, ct);

        _logger.LogInformation("Order {Number} moved to {Status}", order.OrderNumber, order.Status);

        var dto = ToDto(order);
        await NotifyAsync(dto, previousStatus.ToString(), change: "status",
            reasonCode: "order.status.changed", ct);
        return dto;
    }

    /// <summary>
    /// Pushes one order change to the screens that show orders, so a row updates without a refetch and
    /// without the client polling. A failed push must not fail the request that caused it: the row is
    /// already saved, and the next fetch still sees the truth.
    /// </summary>
    private async Task NotifyAsync(
        OrderDto order, string? previousStatus, string change, string reasonCode, CancellationToken ct)
    {
        var update = new OrderRealtimeUpdate(
            order.Id, order.OrderNumber, order.Status, previousStatus, order.PaymentStatus,
            order.SubTotal, order.Discount, order.Tax, order.Total, order.PaidAmount,
            order.BranchId, order.CustomerId, order.CustomerName, change, reasonCode,
            new Dictionary<string, string?>
            {
                ["orderNumber"] = order.OrderNumber,
                ["fromStatus"] = previousStatus,
                ["toStatus"] = order.Status,
                ["total"] = order.Total.ToString("0.00", CultureInfo.InvariantCulture),
                ["paidAmount"] = order.PaidAmount.ToString("0.00", CultureInfo.InvariantCulture),
                ["customerName"] = order.CustomerName
            },
            _clock.GetUtcNow().UtcDateTime, order.CreatedBy, null);

        try
        {
            await _realtime.PublishAsync(update, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Realtime push failed for order {Number}", order.OrderNumber);
        }
    }

    private async Task<Warehouse> ResolveWarehouseAsync(Guid branchId, Guid? warehouseId, CancellationToken ct)
    {
        if (warehouseId.HasValue)
        {
            return await _uow.Repository<Warehouse>().GetByIdAsync(warehouseId.Value, ct)
                   ?? throw Validation("WarehouseId", "The warehouse does not exist.");
        }

        return await _uow.Repository<Warehouse>().Query()
            .Where(w => w.BranchId == branchId && w.IsActive)
            .OrderBy(w => w.Code)
            .FirstOrDefaultAsync(ct)
            ?? throw Validation("WarehouseId", "This branch has no active warehouse to fulfil from.");
    }

    /// <summary>
    /// Whether a ceiling request was raised for the order as it stands now. The request froze the discount
    /// and the total it was about; comparing those figures is what makes an edit - not a clock - the thing
    /// that retires a decision. A payload without the figures (an older row) is treated as current, so the
    /// guard fails closed.
    /// </summary>
    private static bool IsAboutCurrentFigures(string? payloadJson, Order order)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return true;

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return true;

            var matches = true;

            if (document.RootElement.TryGetProperty("Discount", out var discount)
                && discount.ValueKind == JsonValueKind.Number)
                matches &= discount.GetDecimal() == order.Discount;

            if (document.RootElement.TryGetProperty("OrderTotal", out var total)
                && total.ValueKind == JsonValueKind.Number)
                matches &= total.GetDecimal() == order.Total;

            return matches;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private Task<Order?> LoadAsync(Guid id, bool tracking, CancellationToken ct)
    {
        IQueryable<Order> query = _uow.Repository<Order>().Query()
            .Include(o => o.Customer)
            .Include(o => o.Branch)
            .Include(o => o.Warehouse)
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .Include(o => o.Payments);

        if (!tracking) query = query.AsNoTracking();
        return query.FirstOrDefaultAsync(o => o.Id == id, ct);
    }

    private static OrderDto ToDto(Order order) => new(
        order.Id, order.OrderNumber, order.CustomerId, order.Customer?.Name ?? string.Empty,
        order.BranchId, order.Branch?.Name ?? string.Empty,
        order.WarehouseId, order.Warehouse?.Name ?? string.Empty,
        order.Status.ToString(), order.PaymentStatus.ToString(),
        order.SubTotal, order.Discount, order.Tax, order.Total, order.PaidAmount,
        order.Notes, order.CancellationReason, order.ConfirmedAtUtc, order.CompletedAtUtc, order.CreatedAt,
        order.Items.Select(i => new OrderItemDto(
            i.Id, i.ProductId, i.Product?.Sku ?? string.Empty, i.Product?.Name ?? string.Empty,
            i.Quantity, i.UnitPrice, i.LineTotal)).ToList(), order.CreatedBy, null);

    /// <summary>
    /// Fills createdByName for a page of orders with one query, so the list can tell a salesperson which rows
    /// are theirs without a request per row.
    /// </summary>
    private async Task<PagedResult<OrderDto>> WithCreatorNamesAsync(PagedResult<OrderDto> page, CancellationToken ct)
    {
        var ids = page.Items.Where(o => o.CreatedBy.HasValue).Select(o => o.CreatedBy!.Value).Distinct().ToList();
        if (ids.Count == 0) return page;

        var names = await _uow.Repository<User>().Query().AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName })
            .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        return new PagedResult<OrderDto>
        {
            Page = page.Page,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
            Items = page.Items.Select(o => o with
            {
                CreatedByName = o.CreatedBy is { } id && names.TryGetValue(id, out var n) ? n : null
            }).ToList()
        };
    }

    private async Task<string?> CreatorNameAsync(Guid? userId, CancellationToken ct)
    {
        if (userId is not { } id) return null;
        return await _uow.Repository<User>().Query().AsNoTracking()
            .Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct);
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

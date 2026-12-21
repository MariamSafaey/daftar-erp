using System.Text.Json;
using Erp.Application.Common.Approvals;
using Erp.Application.Common.Caching;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Erp.Domain.Approvals;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class ApprovalService : IApprovalService
{
    private readonly IUnitOfWork _uow;
    private readonly INotificationService _notifications;
    private readonly IMessageBus _bus;
    private readonly ICurrentUserService _currentUser;
    private readonly ICacheService _cache;
    private readonly TimeProvider _clock;
    private readonly ILogger<ApprovalService> _logger;

    public ApprovalService(
        IUnitOfWork uow, INotificationService notifications, IMessageBus bus, ICurrentUserService currentUser,
        ICacheService cache, TimeProvider clock, ILogger<ApprovalService> logger)
    {
        _uow = uow;
        _notifications = notifications;
        _bus = bus;
        _currentUser = currentUser;
        _cache = cache;
        _clock = clock;
        _logger = logger;
    }

    public async Task<PagedResult<ApprovalDto>> GetPagedAsync(ApprovalQuery query, CancellationToken ct = default)
    {
        var ladder = await ApprovalPolicyReader.LadderAsync(_uow, ct);
        var me = _currentUser.UserId;
        var myLevel = me is null ? 0 : await ApprovalPolicyReader.LevelForUserAsync(_uow, me.Value, ct);

        IQueryable<ApprovalRequest> approvals = _uow.Repository<ApprovalRequest>().Query()
            .AsNoTracking()
            .Include(a => a.RequestedBy)
            .Include(a => a.ReviewedBy);

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!Enum.TryParse<ApprovalStatus>(query.Status, ignoreCase: true, out var status))
                throw new ValidationAppException(new Dictionary<string, string[]>
                {
                    [nameof(query.Status)] = new[] { $"Unknown approval status '{query.Status}'." }
                });

            approvals = approvals.Where(a => a.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var entityType = query.EntityType.Trim();
            approvals = approvals.Where(a => a.EntityType == entityType);
        }

        if (query.RequestedByUserId.HasValue)
            approvals = approvals.Where(a => a.RequestedByUserId == query.RequestedByUserId.Value);

        // An approver's own inbox: only what they are allowed to decide, never their own request.
        if (query.AwaitingMe == true)
        {
            approvals = approvals.Where(a =>
                a.Status == ApprovalStatus.Pending && a.RequiredApprovalLevel <= myLevel);

            if (me is not null)
                approvals = approvals.Where(a => a.RequestedByUserId != me.Value);
        }

        approvals = approvals.OrderByDescending(a => a.CreatedAt);
        return await approvals.ToPagedResultAsync(query, a => ToDto(a, ladder, myLevel, me), ct);
    }

    public async Task<ApprovalDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var approval = await LoadAsync(id, tracking: false, ct) ?? throw new NotFoundException("Approval request", id);

        var ladder = await ApprovalPolicyReader.LadderAsync(_uow, ct);
        var me = _currentUser.UserId;
        var myLevel = me is null ? 0 : await ApprovalPolicyReader.LevelForUserAsync(_uow, me.Value, ct);

        return ToDto(approval, ladder, myLevel, me);
    }

    public Task<ApprovalDto> CreateAsync(CreateApprovalRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.EntityType) || string.IsNullOrWhiteSpace(request.Action))
            throw new ValidationAppException("Entity type and action are required.");

        var requester = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");

        // A request raised by hand has no rule behind it: the code says so, and the words are the person's.
        return RaiseAsync(request.EntityType.Trim(), request.EntityId, request.Action.Trim(),
            request.PayloadJson, request.Comments, requester, ApprovalRequirement.NotRequired,
            ApprovalDetails.Manual, ct);
    }

    public Task<ApprovalDto> RequestAsync(
        string entityType, Guid entityId, string action, string? payloadJson, string? comments,
        Guid requestedByUserId, CancellationToken ct = default) =>
        RaiseAsync(entityType, entityId, action, payloadJson, comments, requestedByUserId,
            ApprovalRequirement.NotRequired, null, ct);

    public Task<ApprovalDto> RequestAsync(
        string entityType, Guid entityId, string action, string? payloadJson, string? comments,
        Guid requestedByUserId, ApprovalRequirement requirement, ApprovalDetails? details = null,
        CancellationToken ct = default) =>
        RaiseAsync(entityType, entityId, action, payloadJson, comments, requestedByUserId, requirement, details, ct);

    private async Task<ApprovalDto> RaiseAsync(
        string entityType, Guid entityId, string action, string? payloadJson, string? comments,
        Guid requestedByUserId, ApprovalRequirement requirement, ApprovalDetails? details,
        CancellationToken ct)
    {
        var approval = new ApprovalRequest
        {
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            PayloadJson = payloadJson,
            // Comments stay what a person typed. A generated sentence would arrive in the reader's language
            // as English, so the reason travels as a code plus its facts instead.
            Comments = comments,
            ReasonCode = details?.ReasonCode,
            DetailsJson = ApprovalDetailsJson.Serialize(details?.Facts),
            RequestedByUserId = requestedByUserId,
            Status = ApprovalStatus.Pending,
            RequiredApprovalLevel = requirement.RequiredApprovalLevel
        };

        await _uow.Repository<ApprovalRequest>().AddAsync(approval, ct);
        await _uow.SaveChangesAsync(ct);

        var requester = await _uow.Repository<User>().GetByIdAsync(requestedByUserId, ct);
        var who = requester?.FullName ?? "A user";

        var ladder = await ApprovalPolicyReader.LadderAsync(_uow, ct);
        var decidingRoles = ApprovalPolicyReader.DecidingRoleNames(ladder, approval.RequiredApprovalLevel);

        if (approval.RequiredApprovalLevel > 0 && ApprovalPolicyReader.RoleNameForLevel(ladder, approval.RequiredApprovalLevel) is null)
            _logger.LogWarning(
                "Approval {ApprovalId} needs level {Level}, but no role at or above that level holds {Permission}. "
                + "Nobody can decide it until the approval ladder is configured.",
                approval.Id, approval.RequiredApprovalLevel, "approvals.decide");

        await _notifications.SendToRolesAsync(decidingRoles,
            $"Approval needed: {action}",
            $"{who} raised a request for {entityType}. {comments}".Trim(),
            NotificationType.ApprovalRequested,
            approval.ReasonCode, ApprovalDetailsJson.Parse(approval.DetailsJson), ct);

        await _bus.PublishAsync(new ApprovalRequestedEvent(Guid.NewGuid(), approval.Id, entityType, action,
            requestedByUserId, _clock.GetUtcNow().UtcDateTime), RoutingKeys.ApprovalRequested, ct);

        _logger.LogInformation(
            "Approval {ApprovalId} requested for {Action} on {EntityType} ({Reason}), waiting on level {Level} ({Roles})",
            approval.Id, action, entityType, approval.ReasonCode ?? "no reason code",
            approval.RequiredApprovalLevel, string.Join(", ", decidingRoles));

        return await GetByIdAsync(approval.Id, ct);
    }

    public Task<ApprovalDto> ApproveAsync(Guid id, DecideApprovalRequest request, CancellationToken ct = default) =>
        DecideAsync(id, approve: true, request.Comments, ct);

    public Task<ApprovalDto> RejectAsync(Guid id, DecideApprovalRequest request, CancellationToken ct = default) =>
        DecideAsync(id, approve: false, request.Comments, ct);

    private async Task<ApprovalDto> DecideAsync(Guid id, bool approve, string? comments, CancellationToken ct)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var reviewerId = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");

        var ladder = await ApprovalPolicyReader.LadderAsync(_uow, ct);
        var reviewerLevel = await ApprovalPolicyReader.LevelForUserAsync(_uow, reviewerId, ct);
        ApprovalRequest decided = null!;

        await _uow.ExecuteInTransactionAsync(async token =>
        {
            var approval = await LoadAsync(id, tracking: true, token)
                           ?? throw new NotFoundException("Approval request", id);

            // Check the state before running the action: a decided request must never apply twice.
            if (approval.Status != ApprovalStatus.Pending)
                throw new ConflictException(
                    $"This request was already {approval.Status.ToString().ToLowerInvariant()} and cannot be decided again.");

            // The rung that must decide is frozen on the request. A reviewer below it can neither approve
            // nor reject: rejecting is a decision too, and it is not theirs to make.
            if (reviewerLevel < approval.RequiredApprovalLevel)
            {
                var requiredRole = ApprovalPolicyReader.RoleNameForLevel(ladder, approval.RequiredApprovalLevel);
                throw new ForbiddenException(requiredRole is null
                    ? $"This request must be decided at approval level {approval.RequiredApprovalLevel} or above."
                    : $"This request must be decided by {requiredRole} or above. You are at approval level {reviewerLevel}.");
            }

            if (approve)
            {
                await ExecuteAsync(approval, now, token);
                approval.Approve(reviewerId, reviewerLevel, comments, now);
            }
            else
            {
                approval.Reject(reviewerId, reviewerLevel, comments, now);
            }

            _uow.Repository<ApprovalRequest>().Update(approval);

            try
            {
                await _uow.SaveChangesAsync(token);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                // Someone else decided this request between our read and our write. The UPDATE carried
                // "WHERE Status = Pending" (and the row version on SQL Server), so it touched no rows and
                // the queued action was applied exactly once, by the other approver. Fail cleanly.
                throw new ConflictException(
                    "This request was decided by someone else a moment ago. Reload it to see the outcome.", ex);
            }

            decided = approval;
        }, ct);

        // The decision itself has to travel as data too: a client that renders its own language cannot read
        // "approved" out of an English title, and without this both outcomes read the same to the requester.
        var decidedFacts = ApprovalDetailsJson.Parse(decided.DetailsJson) is { } requested
            ? new Dictionary<string, string?>(requested)
            : new Dictionary<string, string?>();

        decidedFacts["decision"] = approve ? "approved" : "rejected";

        var reviewer = await _uow.Repository<User>().GetByIdAsync(reviewerId, ct);
        if (!string.IsNullOrWhiteSpace(reviewer?.FullName))
            decidedFacts["decidedBy"] = reviewer!.FullName;

        await _notifications.SendAsync(decided.RequestedByUserId,
            $"Your request was {(approve ? "approved" : "rejected")}",
            $"{decided.Action} on {decided.EntityType}. {(string.IsNullOrWhiteSpace(comments) ? string.Empty : comments)}".Trim(),
            NotificationType.ApprovalDecided,
            decided.ReasonCode, decidedFacts, ct);

        await _bus.PublishAsync(new ApprovalDecidedEvent(Guid.NewGuid(), decided.Id, decided.Status.ToString(),
            decided.RequestedByUserId, reviewerId, now), RoutingKeys.ApprovalDecided, ct);

        _logger.LogInformation("Approval {ApprovalId} {Status} by {Reviewer} at level {Level}",
            id, decided.Status, reviewerId, reviewerLevel);
        return await GetByIdAsync(id, ct);
    }

    /// <summary>Applies the queued action. Runs inside the same transaction as the decision.</summary>
    private async Task ExecuteAsync(ApprovalRequest approval, DateTime now, CancellationToken ct)
    {
        switch (approval.Action)
        {
            case "stock.adjust":
                await ApplyStockAdjustmentAsync(approval, now, ct);
                break;

            case "order.cancel":
                await ApplyOrderCancellationAsync(approval, now, ct);
                break;

            case "order.discount":
            case "order.total":
                // The discount or the total is already on the order; approval only unblocks confirmation.
                break;

            default:
                throw new DomainException($"No handler is registered for approval action '{approval.Action}'.",
                    "approval_action_unsupported");
        }
    }

    private async Task ApplyStockAdjustmentAsync(ApprovalRequest approval, DateTime now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(approval.PayloadJson))
            throw new DomainException("The approval request carries no payload to apply.", "approval_payload_missing");

        var payload = JsonSerializer.Deserialize<StockAdjustmentPayload>(approval.PayloadJson)
                      ?? throw new DomainException("The approval payload could not be read.", "approval_payload_invalid");

        var stock = await _uow.Repository<StockItem>().Query()
            .FirstOrDefaultAsync(s => s.ProductId == payload.ProductId && s.WarehouseId == payload.WarehouseId, ct);

        if (stock is null)
        {
            stock = new StockItem { ProductId = payload.ProductId, WarehouseId = payload.WarehouseId, Quantity = 0 };
            await _uow.Repository<StockItem>().AddAsync(stock, ct);
        }

        stock.ApplyDelta(payload.Quantity);
        _uow.Repository<StockItem>().Update(stock);

        await _uow.Repository<StockMovement>().AddAsync(new StockMovement
        {
            ProductId = payload.ProductId,
            WarehouseId = payload.WarehouseId,
            Quantity = payload.Quantity,
            Type = payload.Type,
            Reference = payload.Reference,
            Notes = payload.Notes ?? $"Approved by request {approval.Id}",
            OccurredAt = now
        }, ct);

        await _cache.RemoveAsync(CacheKeys.StockByWarehouse(payload.WarehouseId), ct);
        await _cache.RemoveAsync(CacheKeys.Product(payload.ProductId), ct);
    }

    private async Task ApplyOrderCancellationAsync(ApprovalRequest approval, DateTime now, CancellationToken ct)
    {
        var payload = string.IsNullOrWhiteSpace(approval.PayloadJson)
            ? new OrderCancellationPayload("Approved cancellation")
            : JsonSerializer.Deserialize<OrderCancellationPayload>(approval.PayloadJson)
              ?? new OrderCancellationPayload("Approved cancellation");

        var order = await _uow.Repository<Order>().Query()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == approval.EntityId, ct)
            ?? throw new NotFoundException("Order", approval.EntityId);

        var needsRestock = order.Status is OrderStatus.Confirmed or OrderStatus.Paid;
        order.Cancel(payload.Reason, now);

        if (needsRestock)
        {
            foreach (var item in order.Items)
            {
                var stock = await _uow.Repository<StockItem>().Query()
                    .FirstOrDefaultAsync(s => s.ProductId == item.ProductId && s.WarehouseId == order.WarehouseId, ct);

                if (stock is null)
                {
                    stock = new StockItem { ProductId = item.ProductId, WarehouseId = order.WarehouseId, Quantity = 0 };
                    await _uow.Repository<StockItem>().AddAsync(stock, ct);
                }

                stock.ApplyDelta(item.Quantity);
                _uow.Repository<StockItem>().Update(stock);

                await _uow.Repository<StockMovement>().AddAsync(new StockMovement
                {
                    ProductId = item.ProductId,
                    WarehouseId = order.WarehouseId,
                    Quantity = item.Quantity,
                    Type = StockMovementType.Return,
                    Reference = order.OrderNumber,
                    Notes = "Order cancelled after approval",
                    OccurredAt = now
                }, ct);
            }

            await _cache.RemoveAsync(CacheKeys.StockByWarehouse(order.WarehouseId), ct);
        }

        _uow.Repository<Order>().Update(order);
    }

    private Task<ApprovalRequest?> LoadAsync(Guid id, bool tracking, CancellationToken ct)
    {
        IQueryable<ApprovalRequest> query = _uow.Repository<ApprovalRequest>().Query()
            .Include(a => a.RequestedBy)
            .Include(a => a.ReviewedBy);

        if (!tracking) query = query.AsNoTracking();
        return query.FirstOrDefaultAsync(a => a.Id == id, ct);
    }

    /// <summary>
    /// The ladder and the caller's level are passed in so a page of approvals costs one extra query, not
    /// one per row. "Waiting on" is computed from the live ladder, so a role renamed or moved this morning
    /// is reflected here without touching the request.
    /// </summary>
    private static ApprovalDto ToDto(
        ApprovalRequest approval, IReadOnlyList<ApprovalCeiling> ladder, int callerLevel, Guid? callerId)
    {
        var pending = approval.Status == ApprovalStatus.Pending;

        var awaiting = pending
            ? ApprovalPolicyReader.DecidingRoleNames(ladder, approval.RequiredApprovalLevel)
            : Array.Empty<string>();

        var canDecide = pending && callerId is not null &&
                        approval.CanBeDecidedBy(callerId.Value, callerLevel);

        return new ApprovalDto(
            approval.Id, approval.EntityType, approval.EntityId, approval.Action,
            approval.RequestedByUserId, approval.RequestedBy?.FullName ?? string.Empty,
            approval.Status.ToString(), approval.ReviewedByUserId, approval.ReviewedBy?.FullName,
            approval.ReviewedAtUtc, approval.Comments, approval.DecisionComments, approval.PayloadJson,
            approval.CreatedAt, approval.RequiredApprovalLevel, awaiting, canDecide,
            approval.ReasonCode, ApprovalDetailsJson.Parse(approval.DetailsJson));
    }
}

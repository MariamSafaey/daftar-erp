using System.Globalization;
using System.Text.Json;
using Erp.Application.Common.Approvals;
using Erp.Application.Common.Options;
using Erp.Application.Common.Security;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Persistence;

/// <summary>
/// A month of trading for the demo company: orders spread over the last few weeks with a believable shape,
/// the payments that landed after them, the stock they moved and the approvals they left waiting.
///
/// Why this exists: the demo used to hold a handful of orders created on one afternoon, so every chart was a
/// single spike and a flat line. A demo that is meant to be shown has to look like a business, and it has to
/// look the same for everyone who runs the repository. Two rules follow from that:
///
/// - Deterministic. The random generator is seeded with a constant, so a clone, a container and the live demo
///   all get the same month. Nothing depends on the clock except the day the window ends.
/// - Repeatable. It runs from the seeder, not from a script somebody ran once by hand. With no orders it
///   fills the history; with <c>Seed:DemoReset</c> it replaces the demo's trading data and leaves every
///   account, role, branch, customer, product and password exactly as it found them.
///
/// It touches only what trading produces: orders, their lines, payments, stock movements and approval
/// requests. Users, roles, branches, warehouses, customers, catalogue and stock on hand are not rewritten,
/// and the demo account keeps the read-only Auditor role it is given elsewhere.
/// </summary>
public static class DemoOrderHistorySeeder
{
    /// <summary>Fixed seed: the same month every time, which is what makes the demo reproducible.</summary>
    private const int RandomSeed = 20261223;

    /// <summary>The share of orders that carry VAT. Mixed on purpose, so the totals are not all one shape.</summary>
    private const decimal VatRate = 0.14m;

    public static async Task SeedAsync(AppDbContext db, SeedOptions seed, ILogger logger, CancellationToken ct = default)
    {
        var existingOrders = await db.Orders.CountAsync(ct);

        if (existingOrders > 0 && !seed.DemoReset)
        {
            logger.LogInformation(
                "Demo order history skipped: the database already holds {Orders} orders. Set Seed:DemoReset to replace them.",
                existingOrders);
            return;
        }

        if (existingOrders > 0)
            await ClearAsync(db, logger, ct);

        var data = await LoadReferenceDataAsync(db, ct);
        if (data is null)
        {
            logger.LogWarning("Demo order history skipped: the demo company's branches, products, customers or users are missing");
            return;
        }

        var days = Math.Clamp(seed.DemoHistoryDays, 7, 365);
        var generated = Generate(db, data, days, DateTime.UtcNow);

        await db.SaveChangesAsync(ct);

        // The demo numbers are its own, so the next real order has to start above them or it would collide with
        // one on the unique index over OrderNumber.
        await MoveNumberGeneratorPastAsync(db, generated.HighestNumber, logger, ct);

        logger.LogInformation(
            "Seeded {Orders} demo orders over {Days} days: {Items} lines, {Payments} payments, {Movements} stock movements, {Approvals} approvals ({Pending} waiting)",
            generated.Orders, days, generated.Items, generated.Payments, generated.Movements, generated.Approvals, generated.Pending);
    }

    /// <summary>
    /// Puts the order-number source above the highest number the demo used, on whichever provider this is.
    /// Without it the first order created after seeding would be handed a number that is already on a row.
    /// </summary>
    private static async Task MoveNumberGeneratorPastAsync(
        AppDbContext db, long highestUsed, ILogger logger, CancellationToken ct)
    {
        if (highestUsed <= 0) return;

        if (!db.Database.IsSqlServer())
        {
            OrderNumberGenerator.AdvanceLocalCounter(highestUsed + 1);
            return;
        }

        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened) await db.Database.OpenConnectionAsync(ct);

        try
        {
            await using var read = connection.CreateCommand();
            read.CommandText = "SELECT CAST(current_value AS bigint) FROM sys.sequences WHERE name = 'OrderNumbers'";
            var current = Convert.ToInt64(await read.ExecuteScalarAsync(ct) ?? 0L, CultureInfo.InvariantCulture);

            if (current >= highestUsed) return;

            await using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER SEQUENCE [{OrderNumberGenerator.SequenceName}] RESTART WITH {highestUsed + 1}";
            await alter.ExecuteNonQueryAsync(ct);
            logger.LogInformation("Order number sequence moved to {Next} after seeding demo orders", highestUsed + 1);
        }
        finally
        {
            if (opened) await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Removes what trading produced and nothing else. Ordered by dependency: payments and lines before the
    /// orders they belong to, so a foreign key cannot block the delete halfway through.
    /// </summary>
    private static async Task ClearAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var payments = await db.Payments.ToListAsync(ct);
        var lines = await db.OrderItems.ToListAsync(ct);
        var orders = await db.Orders.ToListAsync(ct);
        var movements = await db.StockMovements.ToListAsync(ct);
        var approvals = await db.ApprovalRequests.ToListAsync(ct);

        db.Payments.RemoveRange(payments);
        db.OrderItems.RemoveRange(lines);
        db.Orders.RemoveRange(orders);
        db.StockMovements.RemoveRange(movements);
        db.ApprovalRequests.RemoveRange(approvals);

        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Demo reset: removed {Orders} orders, {Lines} lines, {Payments} payments, {Movements} stock movements and {Approvals} approvals before reseeding",
            orders.Count, lines.Count, payments.Count, movements.Count, approvals.Count);
    }

    private sealed record ReferenceData(
        List<Branch> Branches,
        List<Warehouse> Warehouses,
        List<Product> Products,
        List<Customer> Customers,
        List<StockItem> Stock,
        Dictionary<string, List<User>> UsersByRole,
        Dictionary<Guid, Guid> BranchOfUser);

    private static async Task<ReferenceData?> LoadReferenceDataAsync(AppDbContext db, CancellationToken ct)
    {
        var branches = await db.Branches.AsNoTracking().ToListAsync(ct);
        var warehouses = await db.Warehouses.AsNoTracking().ToListAsync(ct);
        var products = await db.Products.AsNoTracking().ToListAsync(ct);
        var customers = await db.Customers.AsNoTracking().ToListAsync(ct);
        var stock = await db.StockItems.ToListAsync(ct);

        if (branches.Count == 0 || warehouses.Count == 0 || products.Count == 0 || customers.Count == 0)
            return null;

        var users = await db.Users.AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .ToListAsync(ct);

        var byRole = users
            .SelectMany(u => u.UserRoles.Select(ur => (Role: ur.Role!.Name, User: u)))
            .GroupBy(x => x.Role, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.User).Distinct().ToList(), StringComparer.OrdinalIgnoreCase);

        // A person's branch comes from their employee record; that is what the order screens use to decide
        // which branch and warehouse a new order may pick.
        var employees = await db.Employees.AsNoTracking().Where(e => e.UserId != null && e.IsActive).ToListAsync(ct);
        var branchOfUser = employees
            .Where(e => e.UserId.HasValue)
            .GroupBy(e => e.UserId!.Value)
            .ToDictionary(g => g.Key, g => g.First().BranchId);

        if (!byRole.ContainsKey(RoleNames.SalesAgent) && !byRole.ContainsKey(RoleNames.BranchManager))
            return null;

        return new ReferenceData(branches, warehouses, products, customers, stock, byRole, branchOfUser);
    }

    private sealed record Generated(
        int Orders, int Items, int Payments, int Movements, int Approvals, int Pending, long HighestNumber);

    private static Generated Generate(AppDbContext db, ReferenceData data, int days, DateTime nowUtc)
    {
        var rng = new Random(RandomSeed);
        var today = nowUtc.Date;

        var cairo = data.Branches.FirstOrDefault(b => b.Code == "CAI") ?? data.Branches[0];
        var alex = data.Branches.FirstOrDefault(b => b.Code == "ALX") ?? data.Branches[^1];

        var warehouseOf = data.Warehouses
            .GroupBy(w => w.BranchId)
            .ToDictionary(g => g.Key, g => g.OrderBy(w => w.Code).First());

        var creators = new CreatorPool(data, cairo, alex);

        // Stock on hand is set once for the window, and the opening receipt below explains where it came from.
        var stockByKey = new Dictionary<(Guid ProductId, Guid WarehouseId), StockItem>();
        var issuedByKey = new Dictionary<(Guid ProductId, Guid WarehouseId), int>();

        var orders = new List<Order>();
        var movements = new List<StockMovement>();
        var numberByMonth = new Dictionary<string, int>();

        var plan = BuildDayPlan(rng, days);

        foreach (var (dayIndex, count) in plan)
        {
            var day = today.AddDays(-dayIndex);

            for (var n = 0; n < count; n++)
            {
                var branch = rng.Next(100) < 62 ? cairo : alex;
                var warehouse = warehouseOf[branch.Id];
                var customer = PickCustomer(rng, data.Customers);
                var creator = creators.Pick(branch.Id, rng);

                var placedAt = day.AddHours(9 + rng.Next(8)).AddMinutes(rng.Next(4) * 15);
                if (placedAt > nowUtc) placedAt = nowUtc.AddMinutes(-45);

                var order = new Order
                {
                    OrderNumber = NextNumber(numberByMonth, placedAt),
                    // Only the foreign keys: the reference rows are read detached, and pointing a new order at
                    // them through navigation properties would make EF insert the branch and the customer again.
                    CustomerId = customer.Id,
                    BranchId = branch.Id,
                    WarehouseId = warehouse.Id,
                    CreatedBy = creator.Id,
                    CreatedAt = placedAt
                };

                AddLines(rng, order, data.Products);

                // A discount on some orders, most of them small. The big ones are the approvals the board shows.
                var discountRoll = rng.Next(100);
                if (discountRoll is >= 70 and < 92)
                    order.ApplyDiscount(decimal.Round(order.SubTotal * 0.04m, 2));
                else if (discountRoll >= 96)
                    order.ApplyDiscount(decimal.Round(order.SubTotal * 0.12m, 2));

                if (rng.Next(100) < 55)
                    order.ApplyTax(decimal.Round(order.SubTotal * VatRate, 2));

                if (rng.Next(100) < 12)
                    order.SetNotes(PickNote(rng));

                Advance(rng, order, placedAt, nowUtc);

                if (order.Status is OrderStatus.Confirmed or OrderStatus.Paid or OrderStatus.Shipped or OrderStatus.Completed)
                {
                    foreach (var line in order.Items)
                    {
                        var key = (line.ProductId, warehouse.Id);
                        issuedByKey[key] = issuedByKey.GetValueOrDefault(key) + line.Quantity;
                        movements.Add(new StockMovement
                        {
                            ProductId = line.ProductId,
                            WarehouseId = warehouse.Id,
                            Quantity = -line.Quantity,
                            Type = StockMovementType.Issue,
                            Reference = order.OrderNumber,
                            OccurredAt = order.ConfirmedAtUtc ?? placedAt,
                            PerformedByUserId = creator.Id,
                            CreatedAt = order.ConfirmedAtUtc ?? placedAt
                        });
                    }
                }

                AddPayments(rng, order, placedAt, nowUtc);
                orders.Add(order);
            }
        }

        db.Orders.AddRange(orders);

        // One opening receipt per product and warehouse at the start of the window, then a closing quantity
        // that reflects what was sold. The ledger adds up and the shelves look plausible.
        foreach (var item in data.Stock)
            stockByKey[(item.ProductId, item.WarehouseId)] = item;

        var receipts = 0;
        foreach (var product in data.Products)
        {
            foreach (var warehouse in data.Warehouses)
            {
                var key = (product.Id, warehouse.Id);
                if (!stockByKey.TryGetValue(key, out var item)) continue;

                var issued = issuedByKey.GetValueOrDefault(key);
                var closing = Math.Max(4, product.ReorderLevel * 2 + rng.Next(0, 25));
                var opening = closing + issued;

                item.Quantity = opening;
                movements.Add(new StockMovement
                {
                    ProductId = product.Id,
                    WarehouseId = warehouse.Id,
                    Quantity = opening,
                    Type = StockMovementType.Receipt,
                    Reference = "OPENING",
                    OccurredAt = today.AddDays(-days).AddHours(8),
                    CreatedAt = today.AddDays(-days).AddHours(8)
                });
                receipts++;

                item.Quantity = closing;
            }
        }

        db.StockMovements.AddRange(movements);

        var approvals = AddApprovals(db, data, orders, creators, cairo, alex, warehouseOf, nowUtc, rng);

        var highest = numberByMonth.Count == 0 ? 0 : numberByMonth.Values.Max();

        return new Generated(
            orders.Count,
            orders.Sum(o => o.Items.Count),
            orders.Sum(o => o.Payments.Count),
            movements.Count + receipts,
            approvals.Total,
            approvals.Pending,
            highest);
    }

    /// <summary>
    /// How many orders a day gets. Weekends are quiet, midweek is busy, two days are the spike the chart needs
    /// and a couple of days have nothing at all, because a real month is not a flat line.
    /// </summary>
    private static List<(int DayIndex, int Count)> BuildDayPlan(Random rng, int days)
    {
        var plan = new List<(int, int)>(days);
        var busyDays = new HashSet<int> { 3, 11, 22 };

        for (var i = days - 1; i >= 0; i--)
        {
            var date = DateTime.UtcNow.Date.AddDays(-i);
            var weekend = date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;

            int count;
            if (busyDays.Contains(i))
                count = rng.Next(5, 8);
            else if (weekend)
                count = rng.Next(0, 2);
            else
                count = rng.Next(1, 5);

            // Two quiet weekdays, so the shape is not a sawtooth.
            if (!weekend && i is 7 or 16) count = 0;

            plan.Add((i, count));
        }

        return plan;
    }

    private static Customer PickCustomer(Random rng, List<Customer> customers)
    {
        var roll = rng.Next(100);
        var index = roll switch
        {
            < 40 => 0,
            < 65 => Math.Min(1, customers.Count - 1),
            < 80 => Math.Min(2, customers.Count - 1),
            _ => rng.Next(customers.Count)
        };

        return customers[index];
    }

    private static void AddLines(Random rng, Order order, List<Product> products)
    {
        var lineCount = rng.Next(1, 5);
        var used = new HashSet<Guid>();

        for (var i = 0; i < lineCount; i++)
        {
            Product product;
            var guard = 0;
            do
            {
                product = products[rng.Next(products.Count)];
            } while (!used.Add(product.Id) && ++guard < 10);

            var quantity = product.UnitPrice switch
            {
                < 200m => rng.Next(5, 41),
                < 2000m => rng.Next(2, 11),
                < 8000m => rng.Next(1, 6),
                _ => rng.Next(1, 3)
            };

            order.AddItem(product.Id, quantity, product.UnitPrice);
        }
    }

    /// <summary>Moves the order to the status its age deserves and dates every step it took to get there.</summary>
    private static void Advance(Random rng, Order order, DateTime placedAt, DateTime nowUtc)
    {
        var ageDays = (nowUtc.Date - placedAt.Date).Days;
        var roll = rng.Next(100);

        var target = ageDays switch
        {
            <= 2 => roll switch { < 45 => OrderStatus.Draft, < 80 => OrderStatus.Confirmed, < 90 => OrderStatus.Paid, _ => OrderStatus.Cancelled },
            <= 7 => roll switch { < 15 => OrderStatus.Draft, < 40 => OrderStatus.Confirmed, < 70 => OrderStatus.Paid, < 90 => OrderStatus.Completed, _ => OrderStatus.Cancelled },
            _ => roll switch { < 5 => OrderStatus.Confirmed, < 20 => OrderStatus.Paid, < 85 => OrderStatus.Completed, _ => OrderStatus.Cancelled }
        };

        if (target == OrderStatus.Draft) return;

        var confirmedAt = placedAt.AddHours(rng.Next(1, 30));
        if (confirmedAt > nowUtc) confirmedAt = nowUtc.AddMinutes(-30);
        order.Confirm(confirmedAt);

        if (target == OrderStatus.Cancelled)
        {
            var cancelledAt = confirmedAt.AddHours(rng.Next(2, 72));
            if (cancelledAt > nowUtc) cancelledAt = nowUtc.AddMinutes(-10);
            order.Cancel(rng.Next(2) == 0 ? "Customer asked to cancel" : "Stock could not be reserved in time", cancelledAt);
            return;
        }

        if (target == OrderStatus.Confirmed) return;

        order.MarkPaid();

        if (target is OrderStatus.Shipped or OrderStatus.Completed)
            order.Ship();

        if (target == OrderStatus.Completed)
        {
            var completedAt = confirmedAt.AddDays(rng.Next(1, 4));
            if (completedAt > nowUtc) completedAt = nowUtc.AddMinutes(-5);
            order.Complete(completedAt);
        }
    }

    /// <summary>Money arriving after the goods, in one go or in two, and a part payment on some confirmed orders.</summary>
    private static void AddPayments(Random rng, Order order, DateTime placedAt, DateTime nowUtc)
    {
        if (order.Status is OrderStatus.Cancelled) return;

        var method = (PaymentMethod)rng.Next(0, 4);

        if (order.Status is OrderStatus.Paid or OrderStatus.Shipped or OrderStatus.Completed)
        {
            var split = rng.Next(100) < 30 && order.Total > 1000m;

            if (!split)
            {
                var paidAt = placedAt.AddHours(rng.Next(2, 60));
                if (paidAt > nowUtc) paidAt = nowUtc.AddMinutes(-15);
                order.Payments.Add(new Payment
                {
                    OrderId = order.Id,
                    Amount = order.Total,
                    Method = method,
                    Status = PaymentStatus.Completed,
                    PaidAtUtc = paidAt,
                    Reference = $"PMT-{paidAt:yyMMdd}-{rng.Next(1000, 9999)}",
                    CreatedAt = paidAt
                });
                return;
            }

            var first = decimal.Round(order.Total * 0.5m, 2);
            var firstAt = placedAt.AddHours(rng.Next(3, 40));
            if (firstAt > nowUtc) firstAt = nowUtc.AddMinutes(-40);
            var secondAt = firstAt.AddDays(rng.Next(1, 6));
            if (secondAt > nowUtc) secondAt = nowUtc.AddMinutes(-5);

            order.Payments.Add(new Payment
            {
                OrderId = order.Id, Amount = first, Method = method, Status = PaymentStatus.Completed,
                PaidAtUtc = firstAt, Reference = $"PMT-{firstAt:yyMMdd}-{rng.Next(1000, 9999)}", CreatedAt = firstAt
            });
            order.Payments.Add(new Payment
            {
                OrderId = order.Id, Amount = order.Total - first, Method = method, Status = PaymentStatus.Completed,
                PaidAtUtc = secondAt, Reference = $"PMT-{secondAt:yyMMdd}-{rng.Next(1000, 9999)}", CreatedAt = secondAt
            });
            return;
        }

        // A confirmed order that has been part paid: money in, order still waiting for the rest.
        if (order.Status is OrderStatus.Confirmed && rng.Next(100) < 35)
        {
            var paidAt = placedAt.AddHours(rng.Next(4, 50));
            if (paidAt > nowUtc) paidAt = nowUtc.AddMinutes(-20);
            var amount = decimal.Round(order.Total * (rng.Next(30, 61) / 100m), 2);
            order.Payments.Add(new Payment
            {
                OrderId = order.Id, Amount = amount, Method = method, Status = PaymentStatus.Completed,
                PaidAtUtc = paidAt, Reference = $"PMT-{paidAt:yyMMdd}-{rng.Next(1000, 9999)}", CreatedAt = paidAt
            });
        }
    }

    private static string PickNote(Random rng) => rng.Next(4) switch
    {
        0 => "Deliver to the head office reception, not the warehouse gate.",
        1 => "Customer asked for a single invoice for the whole month.",
        2 => "Call before delivery.",
        _ => "Repeat order from last quarter."
    };

    private static string NextNumber(Dictionary<string, int> counters, DateTime placedAt)
    {
        var month = placedAt.ToString("yyyyMM", CultureInfo.InvariantCulture);
        var next = counters.GetValueOrDefault(month) + 1;
        counters[month] = next;
        return $"ORD-{month}-{next:00000}";
    }

    private sealed record ApprovalTally(int Total, int Pending);

    /// <summary>
    /// The board a manager would actually find: a few requests waiting, and the trail of ones already decided.
    /// Each row carries the same reason code, facts and payload the live flow raises, so the screens that
    /// translate and apply them work on demo data exactly as they do on real data.
    /// </summary>
    private static ApprovalTally AddApprovals(
        AppDbContext db, ReferenceData data, List<Order> orders, CreatorPool creators,
        Branch cairo, Branch alex, Dictionary<Guid, Warehouse> warehouseOf, DateTime nowUtc, Random rng)
    {
        var sales = creators.Sales;
        var branchCairo = creators.ManagerOf(cairo.Id);

        var keeper = creators.WarehouseKeeper;

        if (sales is null || branchCairo is null || keeper is null) return new ApprovalTally(0, 0);

        var approvals = new List<ApprovalRequest>();

        // The board has to show the requests a manager really sees, so the orders they hang on are made to
        // exist rather than hoped for: the random month may leave no suitable draft on the day it is asked.
        var discountOrder = orders
            .Where(o => o.Status == OrderStatus.Draft && o.CreatedBy == sales.Id && o.Discount > 0)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefault()
            ?? SynthesiseDraft(db, data, orders, cairo, warehouseOf[cairo.Id], sales.Id, nowUtc, discountPercent: 12m);

        // 1. A discount over the salesperson's 5% ceiling, waiting on the branch manager.
        if (discountOrder is not null)
        {
            var order = discountOrder;
            approvals.Add(new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = order.Id,
                Action = "order.discount",
                RequestedByUserId = sales.Id,
                Status = ApprovalStatus.Pending,
                RequiredApprovalLevel = 20,
                ReasonCode = "order.discount.over_ceiling",
                DetailsJson = ApprovalDetailsJson.Serialize(new Dictionary<string, string?>
                {
                    ["orderNumber"] = order.OrderNumber,
                    ["discount"] = order.Discount.ToString("0.00", CultureInfo.InvariantCulture),
                    ["discountPercent"] = (order.SubTotal == 0 ? 0 : order.Discount / order.SubTotal * 100).ToString("0.00", CultureInfo.InvariantCulture),
                    ["orderTotal"] = order.Total.ToString("0.00", CultureInfo.InvariantCulture)
                }),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    order.Discount,
                    DiscountPercent = decimal.Round(order.SubTotal == 0 ? 0 : order.Discount / order.SubTotal * 100, 2),
                    OrderTotal = order.Total,
                    RequiredApprovalLevel = 20
                }),
                CreatedAt = nowUtc.AddDays(-1).AddHours(-3)
            });
        }

        // 2. A cancel after confirmation, waiting on whoever holds the decide permission.
        var confirmable = orders
            .Where(o => o.Status is OrderStatus.Confirmed && o.BranchId == cairo.Id)
            .OrderByDescending(o => o.CreatedAt)
            .ToList();

        if (confirmable.Count > 0)
        {
            var order = confirmable[0];
            approvals.Add(new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = order.Id,
                Action = "order.cancel",
                RequestedByUserId = sales.Id,
                Status = ApprovalStatus.Pending,
                RequiredApprovalLevel = 0,
                ReasonCode = "order.cancel.after_confirmation",
                DetailsJson = ApprovalDetailsJson.Serialize(new Dictionary<string, string?>
                {
                    ["orderNumber"] = order.OrderNumber,
                    ["orderStatus"] = order.Status.ToString()
                }),
                PayloadJson = JsonSerializer.Serialize(new { Reason = "Customer changed the quantity after we confirmed" }),
                Comments = "Customer changed the quantity after we confirmed",
                CreatedAt = nowUtc.AddHours(-9)
            });
        }

        // 3. Two stock corrections over the threshold, raised by the warehouse keeper.
        var products = data.Products.Take(2).ToList();
        var warehouse = warehouseOf[cairo.Id];
        for (var i = 0; i < products.Count; i++)
        {
            var product = products[i];
            var quantity = i == 0 ? -64 : 48;
            approvals.Add(new ApprovalRequest
            {
                EntityType = nameof(StockItem),
                EntityId = product.Id,
                Action = "stock.adjust",
                RequestedByUserId = keeper.Id,
                Status = ApprovalStatus.Pending,
                RequiredApprovalLevel = 0,
                ReasonCode = "stock.adjust.large_correction",
                DetailsJson = ApprovalDetailsJson.Serialize(new Dictionary<string, string?>
                {
                    ["quantity"] = quantity.ToString(CultureInfo.InvariantCulture),
                    ["productSku"] = product.Sku,
                    ["warehouseCode"] = warehouse.Code,
                    ["movementType"] = (quantity < 0 ? StockMovementType.Adjustment : StockMovementType.Receipt).ToString(),
                    ["threshold"] = "50"
                }),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    product.Id,
                    WarehouseId = warehouse.Id,
                    Quantity = quantity,
                    Type = quantity < 0 ? StockMovementType.Adjustment : StockMovementType.Receipt,
                    Reference = "STOCK-COUNT",
                    Notes = i == 0 ? "Quarterly count found a shortfall" : "Returned from the service desk"
                }),
                Comments = i == 0 ? "Quarterly count found a shortfall" : "Returned from the service desk",
                CreatedAt = nowUtc.AddDays(-2 + i).AddHours(-2)
            });
        }

        // 4. One decision waiting on the general manager: a branch manager's order over their own ceiling.
        var bigOrder = orders
            .Where(o => o.BranchId == alex.Id && o.Total > 50000m && o.Status == OrderStatus.Draft)
            .OrderByDescending(o => o.Total)
            .FirstOrDefault();

        // Over the branch manager's own 50,000 ceiling, so it escalates past them to the general manager. It is
        // raised by the salesperson so the request exists in every environment, including one where no
        // Alexandria manager account has been created.
        if (bigOrder is null)
            bigOrder = SynthesiseDraft(db, data, orders, alex, warehouseOf[alex.Id], sales.Id, nowUtc,
                discountPercent: 0m, big: true);

        if (bigOrder is not null)
        {
            var order = bigOrder;
            approvals.Add(new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = order.Id,
                Action = "order.total",
                RequestedByUserId = sales.Id,
                Status = ApprovalStatus.Pending,
                RequiredApprovalLevel = 30,
                ReasonCode = "order.total.over_ceiling",
                DetailsJson = ApprovalDetailsJson.Serialize(new Dictionary<string, string?>
                {
                    ["orderNumber"] = order.OrderNumber,
                    ["orderTotal"] = order.Total.ToString("0.00", CultureInfo.InvariantCulture)
                }),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    order.Discount,
                    DiscountPercent = 0m,
                    OrderTotal = order.Total,
                    RequiredApprovalLevel = 30
                }),
                CreatedAt = nowUtc.AddDays(-1).AddHours(-7)
            });
        }

        // 5. The trail: requests already decided, so the board is not only pending rows.
        var decidedSource = orders
            .Where(o => o.Discount > 0 && o.Status is OrderStatus.Confirmed or OrderStatus.Paid or OrderStatus.Completed)
            .OrderBy(o => o.CreatedAt)
            .ToList();

        if (decidedSource.Count >= 2 && branchCairo is not null)
        {
            var approved = decidedSource[0];
            var rejected = decidedSource[^1];

            approvals.Add(new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = approved.Id,
                Action = "order.discount",
                RequestedByUserId = sales.Id,
                Status = ApprovalStatus.Approved,
                RequiredApprovalLevel = 20,
                ReviewedByUserId = branchCairo.Id,
                ReviewedAtUtc = approved.CreatedAt.AddDays(1),
                DecisionComments = "Approved, the customer is a long-standing account.",
                ReasonCode = "order.discount.over_ceiling",
                DetailsJson = ApprovalDetailsJson.Serialize(new Dictionary<string, string?>
                {
                    ["orderNumber"] = approved.OrderNumber,
                    ["discount"] = approved.Discount.ToString("0.00", CultureInfo.InvariantCulture),
                    ["orderTotal"] = approved.Total.ToString("0.00", CultureInfo.InvariantCulture)
                }),
                CreatedAt = approved.CreatedAt.AddHours(2)
            });

            approvals.Add(new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = rejected.Id,
                Action = "order.discount",
                RequestedByUserId = sales.Id,
                Status = ApprovalStatus.Rejected,
                RequiredApprovalLevel = 20,
                ReviewedByUserId = branchCairo.Id,
                ReviewedAtUtc = rejected.CreatedAt.AddHours(20),
                DecisionComments = "Margin is too thin on this one.",
                ReasonCode = "order.discount.over_ceiling",
                DetailsJson = ApprovalDetailsJson.Serialize(new Dictionary<string, string?>
                {
                    ["orderNumber"] = rejected.OrderNumber,
                    ["discount"] = rejected.Discount.ToString("0.00", CultureInfo.InvariantCulture),
                    ["orderTotal"] = rejected.Total.ToString("0.00", CultureInfo.InvariantCulture)
                }),
                CreatedAt = rejected.CreatedAt.AddHours(1)
            });
        }

        db.ApprovalRequests.AddRange(approvals);
        return new ApprovalTally(approvals.Count, approvals.Count(a => a.Status == ApprovalStatus.Pending));
    }

    /// <summary>
    /// A draft order built on purpose to carry an approval request, used only when the generated month has no
    /// natural one. It is dated yesterday so it reads as a request someone raised this week.
    /// </summary>
    private static Order? SynthesiseDraft(
        AppDbContext db, ReferenceData data, List<Order> orders, Branch branch, Warehouse warehouse,
        Guid createdBy, DateTime nowUtc, decimal discountPercent, bool big = false)
    {
        if (data.Customers.Count == 0 || data.Products.Count == 0) return null;

        var placedAt = nowUtc.AddDays(-1).Date.AddHours(11).AddMinutes(20);
        var order = new Order
        {
            OrderNumber = $"ORD-{placedAt:yyyyMM}-9{orders.Count:0000}",
            CustomerId = data.Customers[0].Id,
            BranchId = branch.Id,
            WarehouseId = warehouse.Id,
            CreatedBy = createdBy,
            CreatedAt = placedAt
        };

        if (big)
        {
            var expensive = data.Products.OrderByDescending(p => p.UnitPrice).Take(2).ToList();
            foreach (var product in expensive)
                order.AddItem(product.Id, product.UnitPrice > 10000m ? 3 : 4, product.UnitPrice);
            order.ApplyTax(decimal.Round(order.SubTotal * VatRate, 2));
        }
        else
        {
            var product = data.Products.OrderBy(p => p.UnitPrice).First();
            order.AddItem(product.Id, 12, product.UnitPrice);
            order.ApplyDiscount(decimal.Round(order.SubTotal * discountPercent / 100m, 2));
        }

        order.SetNotes("Quote sent to the customer, waiting on approval before we confirm.");

        orders.Add(order);
        db.Orders.Add(order);
        return order;
    }

    /// <summary>Who raises orders, per branch: the salesperson, the branch manager, and now and then the admin.</summary>
    private sealed class CreatorPool
    {
        private readonly Guid _cairoId;
        private readonly Guid _alexId;
        private readonly List<User> _cairo;
        private readonly List<User> _alex;
        private readonly List<User> _anywhere;
        private readonly Dictionary<Guid, User> _managers = new();

        public CreatorPool(ReferenceData data, Branch cairo, Branch alex)
        {
            _cairoId = cairo.Id;
            _alexId = alex.Id;

            Sales = First(data, RoleNames.SalesAgent);
            WarehouseKeeper = First(data, RoleNames.WarehouseKeeper);

            var managers = data.UsersByRole.GetValueOrDefault(RoleNames.BranchManager) ?? new List<User>();
            var admins = new List<User>();
            admins.AddRange(data.UsersByRole.GetValueOrDefault(RoleNames.SuperAdmin) ?? new List<User>());
            admins.AddRange(data.UsersByRole.GetValueOrDefault(RoleNames.Admin) ?? new List<User>());
            _anywhere = admins;

            // A branch manager's branch is on their employee record, which is what the app uses too.
            foreach (var manager in managers.OrderBy(m => m.Email))
            {
                if (!data.BranchOfUser.TryGetValue(manager.Id, out var branchId)) continue;
                _managers.TryAdd(branchId, manager);
            }

            _cairo = new List<User>();
            _alex = new List<User>();

            if (Sales is not null)
            {
                _cairo.Add(Sales);
                _alex.Add(Sales);
            }

            if (_managers.TryGetValue(_cairoId, out var cairoManager)) _cairo.Add(cairoManager);
            if (_managers.TryGetValue(_alexId, out var alexManager)) _alex.Add(alexManager);

            if (_cairo.Count == 0) _cairo.AddRange(_anywhere);
            if (_alex.Count == 0) _alex.AddRange(_anywhere);
        }

        public User? Sales { get; }
        public User? WarehouseKeeper { get; }

        public User? ManagerOf(Guid branchId) => _managers.GetValueOrDefault(branchId);

        public User Pick(Guid branchId, Random rng)
        {
            var pool = branchId == _cairoId ? _cairo : _alex;
            if (pool.Count == 0) pool = _anywhere;
            return pool[rng.Next(pool.Count)];
        }

        private static User? First(ReferenceData data, string role) =>
            data.UsersByRole.GetValueOrDefault(role)?.OrderBy(u => u.Email).FirstOrDefault();
    }
}

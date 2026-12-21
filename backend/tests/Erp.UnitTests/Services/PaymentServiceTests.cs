using Erp.Application.DTOs.Sales;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erp.UnitTests.Services;

public class PaymentServiceTests
{
    private static PaymentService Build(TestDb db, FakeBus? bus = null, FakeOrderRealtime? realtime = null) =>
        new(db.Uow, bus ?? new FakeBus(), realtime ?? new FakeOrderRealtime(), db.Clock,
            NullLogger<PaymentService>.Instance);

    private sealed record Fixture(Order Order, Product Product, Warehouse Warehouse, Customer Customer);

    [Fact]
    public async Task ARecordedPayment_IsPushedSoAnOpenOrderViewSeesTheBalanceAndTheStatus()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var realtime = new FakeOrderRealtime();

        await Build(db, realtime: realtime).RecordAsync(f.Order.Id,
            new CreatePaymentRequest(f.Order.Total, PaymentMethod.Cash, null));

        var push = realtime.Last!;
        Assert.Equal("payment", push.Change);
        Assert.Equal("order.payment.recorded", push.ReasonCode);
        Assert.Equal(f.Order.Total, push.PaidAmount);
        Assert.Equal("Paid", push.Status);
    }

    /// <summary>An order already confirmed with stock issued, which is the only state that takes payments.</summary>
    private static async Task<Fixture> SeedConfirmedOrderAsync(
        TestDb db, int quantity = 2, decimal unitPrice = 100m, int stock = 100)
    {
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: stock);
        var customer = new Customer { Name = "Nile Trading Co." };
        db.Context.Customers.Add(customer);

        var order = new Order
        {
            OrderNumber = "ORD-202612-00001",
            CustomerId = customer.Id,
            Customer = customer,
            BranchId = branch.Id,
            WarehouseId = warehouse.Id
        };
        order.AddItem(product.Id, quantity, unitPrice);
        order.Transition(OrderStatus.Confirmed);

        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();
        return new Fixture(order, product, warehouse, customer);
    }

    // ---- recording -----------------------------------------------------------------------------

    [Fact]
    public async Task Record_PartialPayment_LeavesTheOrderConfirmedAndUnpaid()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);

        var payment = await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(80m, PaymentMethod.Cash, "receipt 1"));

        Assert.Equal(80m, payment.Amount);
        Assert.Equal("Completed", payment.Status);
        Assert.Equal("receipt 1", payment.Reference);
        Assert.NotNull(payment.PaidAtUtc);

        var order = await db.Context.Orders.Include(o => o.Payments).FirstAsync(o => o.Id == f.Order.Id);
        Assert.Equal("Confirmed", order.Status.ToString());
        Assert.Equal(PaymentStatus.Pending, order.PaymentStatus);
        Assert.Equal(80m, order.PaidAmount);
    }

    [Fact]
    public async Task Record_FinalPayment_MarksTheOrderPaid()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);

        await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(80m, PaymentMethod.Card, null));
        await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(120m, PaymentMethod.Card, null));

        var order = await db.Context.Orders.Include(o => o.Payments).FirstAsync(o => o.Id == f.Order.Id);
        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(PaymentStatus.Completed, order.PaymentStatus);
        Assert.Equal(200m, order.PaidAmount);
    }

    [Fact]
    public async Task Record_BeyondTheOutstandingBalance_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            service.RecordAsync(f.Order.Id, new CreatePaymentRequest(250m, PaymentMethod.Cash, null)));

        Assert.Equal("payment_exceeds_balance", ex.Code);
        Assert.Equal(0, await db.Context.Payments.CountAsync());
    }

    [Fact]
    public async Task Record_SecondPaymentBeyondTheRemainder_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);

        await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(150m, PaymentMethod.Cash, null));
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            service.RecordAsync(f.Order.Id, new CreatePaymentRequest(60m, PaymentMethod.Cash, null)));

        Assert.Equal("payment_exceeds_balance", ex.Code);
        Assert.Contains("50.00", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Record_WithANonPositiveAmount_IsRejected(decimal amount)
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).RecordAsync(f.Order.Id, new CreatePaymentRequest(amount, PaymentMethod.Cash, null)));

        Assert.True(ex.Errors.ContainsKey("Amount"));
    }

    [Fact]
    public async Task Record_OnADraftOrder_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var order = await db.Context.Orders.FirstAsync(o => o.Id == f.Order.Id);
        order.Status = OrderStatus.Draft;
        await db.Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Build(db).RecordAsync(f.Order.Id, new CreatePaymentRequest(10m, PaymentMethod.Cash, null)));

        Assert.Equal("order_not_confirmed", ex.Code);
    }

    [Fact]
    public async Task Record_OnACancelledOrder_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var order = await db.Context.Orders.FirstAsync(o => o.Id == f.Order.Id);
        order.Status = OrderStatus.Cancelled;
        await db.Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Build(db).RecordAsync(f.Order.Id, new CreatePaymentRequest(10m, PaymentMethod.Cash, null)));

        Assert.Equal("order_cancelled", ex.Code);
    }

    [Fact]
    public async Task Record_OnAnUnknownOrder_IsNotFound()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            Build(db).RecordAsync(Guid.NewGuid(), new CreatePaymentRequest(10m, PaymentMethod.Cash, null)));
    }

    [Fact]
    public async Task Record_PublishesAPaymentCompletedEvent()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var bus = new FakeBus();

        await Build(db, bus).RecordAsync(f.Order.Id, new CreatePaymentRequest(50m, PaymentMethod.Cash, null));

        Assert.Contains(bus.Published, p => p.RoutingKey == "payment.completed");
    }

    // ---- refunds -------------------------------------------------------------------------------

    [Fact]
    public async Task Refund_ReversesThePaymentAndReopensTheBalance()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);
        var payment = await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(200m, PaymentMethod.Card, null));

        var refunded = await service.RefundAsync(payment.Id);

        Assert.Equal("Refunded", refunded.Status);
        Assert.NotNull(refunded.PaidAtUtc);

        var order = await db.Context.Orders.Include(o => o.Payments).FirstAsync(o => o.Id == f.Order.Id);
        Assert.Equal(PaymentStatus.Pending, order.PaymentStatus);
        Assert.Equal(0m, order.PaidAmount);
    }

    [Fact]
    public async Task Refund_Twice_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);
        var payment = await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(100m, PaymentMethod.Cash, null));

        await service.RefundAsync(payment.Id);
        var ex = await Assert.ThrowsAsync<DomainException>(() => service.RefundAsync(payment.Id));

        Assert.Equal("invalid_payment_transition", ex.Code);
    }

    [Fact]
    public async Task Refund_OfOneOfTwoPayments_ReopensTheBalanceButKeepsTheOtherPayment()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);
        var first = await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(100m, PaymentMethod.Cash, null));
        await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(100m, PaymentMethod.Card, null));

        await service.RefundAsync(first.Id);

        var order = await db.Context.Orders.Include(o => o.Payments).FirstAsync(o => o.Id == f.Order.Id);
        Assert.Equal(100m, order.PaidAmount);
        Assert.Equal(PaymentStatus.Pending, order.PaymentStatus);
        Assert.Equal(PaymentStatus.Refunded, order.Payments.Single(p => p.Id == first.Id).Status);
        Assert.Equal(PaymentStatus.Completed, order.Payments.Single(p => p.Id != first.Id).Status);
    }

    [Fact]
    public async Task Refund_OnAnUnknownPayment_IsNotFound()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<NotFoundException>(() => Build(db).RefundAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Refund_PublishesAPaymentRefundedEvent()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var bus = new FakeBus();
        var service = Build(db, bus);
        var payment = await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(100m, PaymentMethod.Cash, null));

        await service.RefundAsync(payment.Id);

        Assert.Contains(bus.Published, p => p.RoutingKey == "payment.refunded");
    }

    // ---- reads ---------------------------------------------------------------------------------

    [Fact]
    public async Task GetForOrder_ReturnsEveryPaymentOnTheOrder()
    {
        using var db = new TestDb();
        var f = await SeedConfirmedOrderAsync(db);
        var service = Build(db);
        await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(50m, PaymentMethod.Cash, null));
        await service.RecordAsync(f.Order.Id, new CreatePaymentRequest(30m, PaymentMethod.Card, null));

        var payments = await service.GetForOrderAsync(f.Order.Id);

        Assert.Equal(2, payments.Count);
        Assert.Equal(80m, payments.Sum(p => p.Amount));
    }

    [Fact]
    public async Task GetForOrder_OnAnUnknownOrder_IsNotFound()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<NotFoundException>(() => Build(db).GetForOrderAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetById_OnAnUnknownPayment_IsNotFound()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<NotFoundException>(() => Build(db).GetByIdAsync(Guid.NewGuid()));
    }
}

using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Xunit;

namespace Erp.UnitTests.Domain;

public class OrderRulesTests
{
    private static Order NewOrder()
    {
        var order = new Order { OrderNumber = "ORD-TEST-00001", CustomerId = Guid.NewGuid(), BranchId = Guid.NewGuid(), WarehouseId = Guid.NewGuid() };
        order.AddItem(Guid.NewGuid(), 2, 100m);
        return order;
    }

    [Fact]
    public void AddItem_ComputesSubtotalAndTotal()
    {
        var order = NewOrder();
        Assert.Equal(200m, order.SubTotal);
        Assert.Equal(200m, order.Total);
    }

    [Fact]
    public void AddItem_RejectsZeroQuantity()
    {
        var order = new Order { OrderNumber = "X" };
        Assert.Throws<DomainException>(() => order.AddItem(Guid.NewGuid(), 0, 10m));
    }

    [Fact]
    public void AddItem_RejectsNegativePrice()
    {
        var order = new Order { OrderNumber = "X" };
        Assert.Throws<DomainException>(() => order.AddItem(Guid.NewGuid(), 1, -1m));
    }

    [Fact]
    public void Discount_CannotExceedSubtotal()
    {
        var order = NewOrder();
        Assert.Throws<DomainException>(() => order.ApplyDiscount(500m));
    }

    [Fact]
    public void DiscountAndTax_ProduceTotal()
    {
        var order = NewOrder();
        order.ApplyDiscount(20m);
        order.ApplyTax(10m);
        Assert.Equal(190m, order.Total);
    }

    [Fact]
    public void Confirm_WithoutItems_Throws()
    {
        var order = new Order { OrderNumber = "X" };
        Assert.Throws<DomainException>(() => order.Confirm(DateTime.UtcNow));
    }

    [Fact]
    public void Confirm_SetsStatusAndTimestamp()
    {
        var order = NewOrder();
        var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        order.Confirm(now);
        Assert.Equal(OrderStatus.Confirmed, order.Status);
        Assert.Equal(now, order.ConfirmedAtUtc);
    }

    [Fact]
    public void Ship_FromDraft_IsRejected()
    {
        var order = NewOrder();
        var ex = Assert.Throws<DomainException>(() => order.Ship());
        Assert.Equal("invalid_order_transition", ex.Code);
    }

    [Fact]
    public void MarkPaid_RequiresConfirmedOrder()
    {
        var order = NewOrder();
        Assert.Throws<DomainException>(() => order.MarkPaid());
    }

    [Fact]
    public void Cancel_RequiresReason()
    {
        var order = NewOrder();
        Assert.Throws<DomainException>(() => order.Cancel("  ", DateTime.UtcNow));
    }

    [Fact]
    public void EditingItems_AfterConfirmation_IsRejected()
    {
        var order = NewOrder();
        order.Confirm(DateTime.UtcNow);
        Assert.Throws<DomainException>(() => order.AddItem(Guid.NewGuid(), 1, 10m));
    }
}

public class StockRulesTests
{
    [Fact]
    public void ApplyDelta_UpdatesQuantity()
    {
        var item = new StockItem { Quantity = 10 };
        item.ApplyDelta(5);
        Assert.Equal(15, item.Quantity);
    }

    [Fact]
    public void ApplyDelta_BelowZero_Throws()
    {
        var item = new StockItem { Quantity = 3 };
        var ex = Assert.Throws<DomainException>(() => item.ApplyDelta(-4));
        Assert.Equal("insufficient_stock", ex.Code);
        Assert.Equal(3, item.Quantity);
    }
}

public class ApprovalRulesTests
{
    private static ApprovalRequest Pending(Guid requester) => new()
    {
        EntityType = "StockItem", EntityId = Guid.NewGuid(), Action = "stock.adjust", RequestedByUserId = requester
    };

    [Fact]
    public void Approve_SetsReviewerAndStatus()
    {
        var request = Pending(Guid.NewGuid());
        var reviewer = Guid.NewGuid();
        request.Approve(reviewer, "ok", DateTime.UtcNow);

        Assert.Equal(ApprovalStatus.Approved, request.Status);
        Assert.Equal(reviewer, request.ReviewedByUserId);
    }

    [Fact]
    public void Requester_CannotDecideOwnRequest()
    {
        var requester = Guid.NewGuid();
        var request = Pending(requester);
        Assert.Throws<DomainException>(() => request.Approve(requester, null, DateTime.UtcNow));
    }

    [Fact]
    public void DecidingTwice_IsRejected()
    {
        var request = Pending(Guid.NewGuid());
        request.Approve(Guid.NewGuid(), null, DateTime.UtcNow);
        Assert.Throws<DomainException>(() => request.Reject(Guid.NewGuid(), null, DateTime.UtcNow));
    }
}

public class TokenRulesTests
{
    [Fact]
    public void ActiveToken_IsActiveUntilRevoked()
    {
        var token = new RefreshToken { ExpiresAtUtc = DateTime.UtcNow.AddDays(1) };
        Assert.True(token.IsActive(DateTime.UtcNow));

        token.Revoke(DateTime.UtcNow, "127.0.0.1", "logout");
        Assert.False(token.IsActive(DateTime.UtcNow));
    }

    [Fact]
    public void ExpiredToken_IsNotActive()
    {
        var token = new RefreshToken { ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1) };
        Assert.False(token.IsActive(DateTime.UtcNow));
    }
}

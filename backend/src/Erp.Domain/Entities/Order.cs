using Erp.Domain.Enums;
using Erp.Domain.Exceptions;

namespace Erp.Domain.Entities;

public class Order : Common.BaseEntity
{
    private static readonly Dictionary<OrderStatus, OrderStatus[]> AllowedTransitions = new()
    {
        [OrderStatus.Draft] = new[] { OrderStatus.Confirmed, OrderStatus.Cancelled },
        [OrderStatus.Confirmed] = new[] { OrderStatus.Paid, OrderStatus.Cancelled },
        [OrderStatus.Paid] = new[] { OrderStatus.Shipped, OrderStatus.Cancelled },
        [OrderStatus.Shipped] = new[] { OrderStatus.Completed },
        [OrderStatus.Completed] = Array.Empty<OrderStatus>(),
        [OrderStatus.Cancelled] = Array.Empty<OrderStatus>()
    };

    public string OrderNumber { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid BranchId { get; set; }
    public Branch? Branch { get; set; }

    /// <summary>The warehouse the order is fulfilled from; stock leaves here at confirmation.</summary>
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Draft;
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public string? Notes { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? ConfirmedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public ICollection<Payment> Payments { get; set; } = new List<Payment>();

    public bool CanEdit => Status == OrderStatus.Draft;

    /// <summary>Sum of completed payments; refunds stop counting because their status changes.</summary>
    public decimal PaidAmount => Payments.Where(p => p.Status == PaymentStatus.Completed).Sum(p => p.Amount);

    public OrderItem AddItem(Guid productId, int quantity, decimal unitPrice)
    {
        EnsureEditable();
        if (quantity <= 0)
            throw new DomainException("Item quantity must be greater than zero.", "invalid_quantity");
        if (unitPrice < 0)
            throw new DomainException("Unit price cannot be negative.", "invalid_price");

        var item = new OrderItem
        {
            OrderId = Id,
            ProductId = productId,
            Quantity = quantity,
            UnitPrice = unitPrice
        };
        Items.Add(item);
        RecalculateTotals();
        return item;
    }

    public void RemoveItem(Guid orderItemId)
    {
        EnsureEditable();
        var item = Items.FirstOrDefault(i => i.Id == orderItemId)
                   ?? throw new NotFoundException("Order item", orderItemId);
        Items.Remove(item);
        RecalculateTotals();
    }

    public void ApplyDiscount(decimal discount)
    {
        EnsureEditable();
        if (discount < 0 || discount > SubTotal)
            throw new DomainException("Discount must be between zero and the subtotal.", "invalid_discount");

        Discount = decimal.Round(discount, 2);
        RecalculateTotals();
    }

    public void ApplyTax(decimal tax)
    {
        EnsureEditable();
        if (tax < 0)
            throw new DomainException("Tax cannot be negative.", "invalid_tax");

        Tax = decimal.Round(tax, 2);
        RecalculateTotals();
    }

    /// <summary>Points the order at another customer. Only while it is still a draft.</summary>
    public void SetCustomer(Guid customerId)
    {
        EnsureEditable();
        if (customerId == Guid.Empty)
            throw new DomainException("An order needs a customer.", "missing_customer");

        CustomerId = customerId;
    }

    /// <summary>
    /// Changes where the order is fulfilled from. Branch and warehouse move together: a warehouse belongs
    /// to one branch, and an order whose warehouse sits in another branch would issue stock from the wrong
    /// shelf when it is confirmed.
    /// </summary>
    public void SetFulfilment(Guid branchId, Guid warehouseId)
    {
        EnsureEditable();
        if (branchId == Guid.Empty || warehouseId == Guid.Empty)
            throw new DomainException("An order needs a branch and a warehouse.", "missing_fulfilment");

        BranchId = branchId;
        WarehouseId = warehouseId;
    }

    public void SetNotes(string? notes)
    {
        EnsureEditable();
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }

    /// <summary>Re-prices a line that is already on the order. The unit price is otherwise frozen at add time.</summary>
    public void UpdateItem(Guid orderItemId, int quantity, decimal unitPrice)
    {
        EnsureEditable();
        if (quantity <= 0)
            throw new DomainException("Item quantity must be greater than zero.", "invalid_quantity");
        if (unitPrice < 0)
            throw new DomainException("Unit price cannot be negative.", "invalid_price");

        var item = Items.FirstOrDefault(i => i.Id == orderItemId)
                   ?? throw new NotFoundException("Order item", orderItemId);

        item.Quantity = quantity;
        item.UnitPrice = unitPrice;
        RecalculateTotals();
    }

    /// <summary>True while the order can still be changed or removed without touching stock or money.</summary>
    public bool IsEditable => CanEdit;

    public void RecalculateTotals()
    {
        SubTotal = decimal.Round(Items.Sum(i => i.LineTotal), 2);
        Total = decimal.Round(SubTotal - Discount + Tax, 2);
        if (Total < 0)
            throw new DomainException("Order total cannot be negative.", "invalid_total");
    }

    public void Confirm(DateTime utcNow)
    {
        if (!Items.Any())
            throw new DomainException("An order needs at least one item before it can be confirmed.", "empty_order");

        Transition(OrderStatus.Confirmed);
        ConfirmedAtUtc = utcNow;
    }

    public void Cancel(string reason, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A cancellation reason is required.", "missing_cancellation_reason");

        Transition(OrderStatus.Cancelled);
        CancellationReason = reason.Trim();
        CancelledAtUtc = utcNow;
    }

    public void MarkPaid()
    {
        Transition(OrderStatus.Paid);
        PaymentStatus = PaymentStatus.Completed;
    }

    public void Ship() => Transition(OrderStatus.Shipped);

    public void Complete(DateTime utcNow)
    {
        Transition(OrderStatus.Completed);
        CompletedAtUtc = utcNow;
    }

    public void Transition(OrderStatus target)
    {
        if (!AllowedTransitions[Status].Contains(target))
            throw new DomainException(
                $"Order cannot move from {Status} to {target}.", "invalid_order_transition");

        Status = target;
    }

    private void EnsureEditable()
    {
        if (!CanEdit)
            throw new DomainException(
                $"Order is {Status} and can no longer be edited.", "order_not_editable");
    }
}

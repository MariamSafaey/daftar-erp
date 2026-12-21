using Erp.Domain.Enums;
using Erp.Domain.Exceptions;

namespace Erp.Domain.Entities;

public class Payment : Common.BaseEntity
{
    public Guid OrderId { get; set; }
    public Order? Order { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public string? Reference { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public DateTime? RefundedAtUtc { get; set; }

    public void Complete(DateTime utcNow)
    {
        if (Status != PaymentStatus.Pending)
            throw new DomainException($"A {Status} payment cannot be completed.", "invalid_payment_transition");

        Status = PaymentStatus.Completed;
        PaidAtUtc = utcNow;
    }

    public void Fail()
    {
        if (Status != PaymentStatus.Pending)
            throw new DomainException($"A {Status} payment cannot fail.", "invalid_payment_transition");

        Status = PaymentStatus.Failed;
    }

    public void Refund(DateTime utcNow)
    {
        if (Status != PaymentStatus.Completed)
            throw new DomainException("Only a completed payment can be refunded.", "invalid_payment_transition");

        Status = PaymentStatus.Refunded;
        RefundedAtUtc = utcNow;
    }
}

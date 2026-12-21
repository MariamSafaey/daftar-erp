namespace Erp.Application.Common.Interfaces;

/// <summary>
/// One order change, as an open screen needs it: the row's own fields, the status it moved from and to, and
/// a code plus facts the interface can turn into a sentence in its own language.
///
/// It carries the figures as well as the status on purpose. A row that only learned "Confirmed" would still
/// have to refetch the order to show the amount that was confirmed, and an open order view would have to
/// refetch everything - which is the polling this replaces.
/// </summary>
/// <param name="Change">What happened: created, status, updated, deleted or payment.</param>
/// <param name="ReasonCode">Stable code to translate, e.g. order.status.changed.</param>
/// <param name="Details">The facts the sentence is about, as display-ready strings.</param>
public record OrderRealtimeUpdate(
    Guid OrderId,
    string OrderNumber,
    string Status,
    string? PreviousStatus,
    string PaymentStatus,
    decimal SubTotal,
    decimal Discount,
    decimal Tax,
    decimal Total,
    decimal PaidAmount,
    Guid BranchId,
    Guid CustomerId,
    string? CustomerName,
    string Change,
    string ReasonCode,
    IReadOnlyDictionary<string, string?> Details,
    DateTime OccurredAtUtc,
    Guid? CreatedBy = null, string? CreatedByName = null);

/// <summary>Realtime delivery of an order change. Implemented over the existing SignalR hub.</summary>
public interface IOrderRealtimeNotifier
{
    Task PublishAsync(OrderRealtimeUpdate update, CancellationToken ct = default);
}

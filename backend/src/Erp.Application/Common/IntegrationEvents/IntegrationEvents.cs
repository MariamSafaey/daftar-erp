namespace Erp.Application.Common.IntegrationEvents;

/// <summary>Routing keys on the erp.events topic exchange. Consumers bind to these.</summary>
public static class RoutingKeys
{
    public const string OrderCreated = "order.created";
    public const string OrderStatusChanged = "order.status";
    public const string PaymentCompleted = "payment.completed";
    public const string PaymentRefunded = "payment.refunded";
    public const string StockLow = "stock.low";
    public const string ApprovalRequested = "approval.requested";
    public const string ApprovalDecided = "approval.decided";
    public const string UserLocked = "user.locked";
}

public record OrderCreatedEvent(
    Guid EventId, Guid OrderId, string OrderNumber, Guid BranchId, Guid CustomerId, decimal Total, DateTime OccurredAt);

public record OrderStatusChangedEvent(
    Guid EventId, Guid OrderId, string OrderNumber, string Status, Guid BranchId, DateTime OccurredAt);

public record PaymentRefundedEvent(
    Guid EventId, Guid OrderId, Guid PaymentId, decimal Amount, DateTime OccurredAt);

public record PaymentCompletedEvent(
    Guid EventId, Guid OrderId, Guid PaymentId, decimal Amount, string Method, DateTime OccurredAt);

public record StockLowEvent(
    Guid EventId, Guid ProductId, string Sku, Guid WarehouseId, int Quantity, int ReorderLevel, DateTime OccurredAt);

public record ApprovalRequestedEvent(
    Guid EventId, Guid ApprovalId, string EntityType, string Action, Guid RequestedByUserId, DateTime OccurredAt);

public record ApprovalDecidedEvent(
    Guid EventId, Guid ApprovalId, string Status, Guid RequestedByUserId, Guid ReviewedByUserId, DateTime OccurredAt);

public record UserLockedEvent(
    Guid EventId, Guid UserId, string Email, DateTime? LockedUntilUtc, DateTime OccurredAt);

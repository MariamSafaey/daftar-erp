namespace Erp.Domain.Enums;

public enum OrderStatus
{
    Draft = 0,
    Confirmed = 1,
    Paid = 2,
    Shipped = 3,
    Completed = 4,
    Cancelled = 5
}

public enum PaymentMethod
{
    Cash = 0,
    Card = 1,
    BankTransfer = 2,
    Wallet = 3
}

public enum PaymentStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2,
    Refunded = 3
}

public enum StockMovementType
{
    Receipt = 0,
    Issue = 1,
    Transfer = 2,
    Adjustment = 3,
    Return = 4
}

public enum ApprovalStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

public enum NotificationType
{
    Info = 0,
    ApprovalRequested = 1,
    ApprovalDecided = 2,
    LowStock = 3,
    OrderStatusChanged = 4,
    AccountLocked = 5,
    PaymentReceived = 6
}

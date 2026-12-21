using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Domain.Enums;

namespace Erp.Application.DTOs.Sales;

public record CustomerDto(Guid Id, string Name, string? Email, string? Phone, string? Address, int OrderCount, DateTime CreatedAt);

public record CreateCustomerRequest(string Name, string? Email, string? Phone, string? Address);

public record UpdateCustomerRequest(string Name, string? Email, string? Phone, string? Address);

public class CustomerQuery : PaginationParams
{
}

public record OrderItemDto(
    Guid Id, Guid ProductId, string Sku, string ProductName, int Quantity, decimal UnitPrice, decimal LineTotal);

public record OrderDto(
    Guid Id, string OrderNumber, Guid CustomerId, string CustomerName, Guid BranchId, string BranchName,
    Guid WarehouseId, string WarehouseName, string Status, string PaymentStatus,
    decimal SubTotal, decimal Discount, decimal Tax, decimal Total, decimal PaidAmount,
    string? Notes, string? CancellationReason, DateTime? ConfirmedAtUtc, DateTime? CompletedAtUtc,
    DateTime CreatedAt, IReadOnlyList<OrderItemDto> Items,
    Guid? CreatedBy = null, string? CreatedByName = null);

public record CreateOrderItemRequest(Guid ProductId, int Quantity, decimal? UnitPrice);

public record CreateOrderRequest(
    Guid CustomerId, Guid BranchId, Guid? WarehouseId, IReadOnlyList<CreateOrderItemRequest> Items,
    decimal? Discount, decimal? Tax, string? Notes);

public record CancelOrderRequest(string Reason);

/// <summary>
/// One line of an edited order. An <paramref name="Id"/> means "this line, changed"; leaving it out means a
/// new line. Lines the request does not carry are removed, because an edit form submits the whole order.
/// </summary>
public record UpdateOrderItemRequest(Guid? Id, Guid ProductId, int Quantity, decimal? UnitPrice);

/// <summary>
/// A full replacement of a draft order's contents. Discount and tax are replaced, not merged: an absent
/// value clears the field, so what the form shows is what the order holds afterwards.
/// </summary>
public record UpdateOrderRequest(
    Guid CustomerId, Guid BranchId, Guid? WarehouseId, IReadOnlyList<UpdateOrderItemRequest> Items,
    decimal? Discount, decimal? Tax, string? Notes);

public class OrderQuery : PaginationParams
{
    public string? Status { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public record PaymentDto(
    Guid Id, Guid OrderId, decimal Amount, string Method, string Status, string? Reference,
    DateTime? PaidAtUtc, DateTime CreatedAt);

public record CreatePaymentRequest(decimal Amount, PaymentMethod Method, string? Reference);

/// <summary>Either the order was cancelled, or the cancellation was queued for approval.</summary>
public record OrderCancelResult(bool Cancelled, OrderDto? Order, ApprovalDto? Approval);

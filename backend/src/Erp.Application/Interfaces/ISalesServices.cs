using Erp.Application.Common.Models;
using Erp.Application.DTOs.Sales;

namespace Erp.Application.Interfaces;

public interface ICustomerService
{
    Task<PagedResult<CustomerDto>> GetPagedAsync(CustomerQuery query, CancellationToken ct = default);
    Task<CustomerDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<CustomerDto> CreateAsync(CreateCustomerRequest request, CancellationToken ct = default);
    Task<CustomerDto> UpdateAsync(Guid id, UpdateCustomerRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IOrderService
{
    Task<PagedResult<OrderDto>> GetPagedAsync(OrderQuery query, CancellationToken ct = default);
    Task<OrderDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<OrderDto> CreateAsync(CreateOrderRequest request, CancellationToken ct = default);

    /// <summary>Edits a draft order. Past draft the order is refused and cancel/return is the route.</summary>
    Task<OrderDto> UpdateAsync(Guid id, UpdateOrderRequest request, CancellationToken ct = default);

    /// <summary>Soft-deletes a draft order and its lines, leaving the history readable in the audit trail.</summary>
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<OrderDto> ConfirmAsync(Guid id, CancellationToken ct = default);
    Task<OrderCancelResult> CancelAsync(Guid id, CancelOrderRequest request, CancellationToken ct = default);
    Task<OrderDto> ShipAsync(Guid id, CancellationToken ct = default);
    Task<OrderDto> CompleteAsync(Guid id, CancellationToken ct = default);
}

public interface IPaymentService
{
    Task<IReadOnlyList<PaymentDto>> GetForOrderAsync(Guid orderId, CancellationToken ct = default);
    Task<PaymentDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PaymentDto> RecordAsync(Guid orderId, CreatePaymentRequest request, CancellationToken ct = default);
    Task<PaymentDto> RefundAsync(Guid paymentId, CancellationToken ct = default);
}

using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Application.DTOs.Sales;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class PaymentService : IPaymentService
{
    private readonly IUnitOfWork _uow;
    private readonly IMessageBus _bus;
    private readonly IOrderRealtimeNotifier _realtime;
    private readonly TimeProvider _clock;
    private readonly ILogger<PaymentService> _logger;

    public PaymentService(
        IUnitOfWork uow, IMessageBus bus, IOrderRealtimeNotifier realtime, TimeProvider clock,
        ILogger<PaymentService> logger)
    {
        _uow = uow;
        _bus = bus;
        _realtime = realtime;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PaymentDto>> GetForOrderAsync(Guid orderId, CancellationToken ct = default)
    {
        if (!await _uow.Repository<Order>().ExistsAsync(o => o.Id == orderId, ct))
            throw new NotFoundException("Order", orderId);

        var payments = await _uow.Repository<Payment>().Query().AsNoTracking()
            .Where(p => p.OrderId == orderId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);

        return payments.Select(ToDto).ToList();
    }

    public async Task<PaymentDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var payment = await _uow.Repository<Payment>().GetByIdAsync(id, ct)
                      ?? throw new NotFoundException("Payment", id);

        return ToDto(payment);
    }

    public async Task<PaymentDto> RecordAsync(Guid orderId, CreatePaymentRequest request, CancellationToken ct = default)
    {
        if (request.Amount <= 0)
            throw Validation(nameof(request.Amount), "The payment amount must be greater than zero.");

        var now = _clock.GetUtcNow().UtcDateTime;

        var payment = await _uow.ExecuteInTransactionAsync(async token =>
        {
            var order = await _uow.Repository<Order>().Query()
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == orderId, token) ?? throw new NotFoundException("Order", orderId);

            if (order.Status == OrderStatus.Draft)
                throw new DomainException("Confirm the order before recording a payment.", "order_not_confirmed");

            if (order.Status == OrderStatus.Cancelled)
                throw new DomainException("A cancelled order cannot take a payment.", "order_cancelled");

            var outstanding = decimal.Round(order.Total - order.PaidAmount, 2);
            if (request.Amount > outstanding)
                throw new DomainException(
                    $"The payment exceeds the outstanding balance of {outstanding:0.00}.", "payment_exceeds_balance");

            var recorded = new Payment
            {
                OrderId = order.Id,
                Order = order,
                Amount = decimal.Round(request.Amount, 2),
                Method = request.Method,
                Status = PaymentStatus.Completed,
                Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
                PaidAtUtc = now
            };

            order.Payments.Add(recorded);
            await _uow.Repository<Payment>().AddAsync(recorded, token);

            if (decimal.Round(order.PaidAmount, 2) >= decimal.Round(order.Total, 2) && order.Status == OrderStatus.Confirmed)
                order.MarkPaid();

            _uow.Repository<Order>().Update(order);
            await _uow.SaveChangesAsync(token);
            return recorded;
        }, ct);

        await _bus.PublishAsync(new PaymentCompletedEvent(Guid.NewGuid(), orderId, payment.Id,
            payment.Amount, payment.Method.ToString(), now), RoutingKeys.PaymentCompleted, ct);

        _logger.LogInformation("Payment {PaymentId} of {Amount} recorded on order {OrderId}",
            payment.Id, payment.Amount, orderId);

        // Money changes the row too: a payment can settle an order and move it to Paid, and an open order
        // view should not have to wait for its next poll to say so.
        await NotifyOrderAsync(orderId, "payment", "order.payment.recorded", ct);

        return ToDto(payment);
    }

    public async Task<PaymentDto> RefundAsync(Guid paymentId, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;

        var payment = await _uow.ExecuteInTransactionAsync(async token =>
        {
            var found = await _uow.Repository<Payment>().Query()
                .Include(p => p.Order)!.ThenInclude(o => o!.Payments)
                .FirstOrDefaultAsync(p => p.Id == paymentId, token) ?? throw new NotFoundException("Payment", paymentId);

            found.Refund(now);

            var order = found.Order!;
            var stillPaid = order.Payments
                .Where(p => p.Id != found.Id && p.Status == PaymentStatus.Completed)
                .Sum(p => p.Amount);

            if (stillPaid < order.Total && order.PaymentStatus == PaymentStatus.Completed)
                order.PaymentStatus = PaymentStatus.Pending;

            _uow.Repository<Payment>().Update(found);
            _uow.Repository<Order>().Update(order);
            await _uow.SaveChangesAsync(token);
            return found;
        }, ct);

        await _bus.PublishAsync(new PaymentRefundedEvent(Guid.NewGuid(), payment.OrderId, payment.Id,
            payment.Amount, now), RoutingKeys.PaymentRefunded, ct);

        _logger.LogInformation("Payment {PaymentId} refunded", paymentId);

        await NotifyOrderAsync(payment.OrderId, "payment", "order.payment.refunded", ct);

        return ToDto(payment);
    }

    /// <summary>Pushes the order's current state after money moved. A failed push must not fail the payment.</summary>
    private async Task NotifyOrderAsync(Guid orderId, string change, string reasonCode, CancellationToken ct)
    {
        try
        {
            var order = await _uow.Repository<Order>().Query().AsNoTracking()
                .Include(o => o.Customer)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order is null) return;

            await _realtime.PublishAsync(new OrderRealtimeUpdate(
                order.Id, order.OrderNumber, order.Status.ToString(), null, order.PaymentStatus.ToString(),
                order.SubTotal, order.Discount, order.Tax, order.Total, order.PaidAmount,
                order.BranchId, order.CustomerId, order.Customer?.Name, change, reasonCode,
                new Dictionary<string, string?>
                {
                    ["orderNumber"] = order.OrderNumber,
                    ["toStatus"] = order.Status.ToString(),
                    ["total"] = order.Total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                    ["paidAmount"] = order.PaidAmount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                },
                _clock.GetUtcNow().UtcDateTime, order.CreatedBy, null), ct);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Realtime push failed for order {OrderId} after a payment", orderId);
        }
    }

    private static PaymentDto ToDto(Payment payment) => new(
        payment.Id, payment.OrderId, payment.Amount, payment.Method.ToString(), payment.Status.ToString(),
        payment.Reference, payment.PaidAtUtc, payment.CreatedAt);

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

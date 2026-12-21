using Erp.Domain.Enums;

namespace Erp.Application.Common.Approvals;

/// <summary>What a queued stock adjustment carries until an approver decides it.</summary>
public record StockAdjustmentPayload(
    Guid ProductId, Guid WarehouseId, int Quantity, StockMovementType Type, string? Reference, string? Notes);

public record OrderCancellationPayload(string Reason);

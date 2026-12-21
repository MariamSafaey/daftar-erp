namespace Erp.Application.Common.Interfaces;

/// <summary>
/// Allocates the next order number.
///
/// The contract is the whole point: two callers asking at the same instant must never receive the same
/// number. Reading the highest existing number and adding one cannot honour that, because two readers
/// see the same maximum. Implementations take the number from a source the database itself serialises.
/// </summary>
public interface IOrderNumberGenerator
{
    Task<string> NextAsync(CancellationToken ct = default);
}

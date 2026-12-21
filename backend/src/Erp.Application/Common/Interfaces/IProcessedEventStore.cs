namespace Erp.Application.Common.Interfaces;

/// <summary>Consumer-side idempotency: remembers which integration events have already been applied.</summary>
public interface IProcessedEventStore
{
    Task<bool> ExistsAsync(string eventId, CancellationToken ct = default);
    Task AddAsync(string eventId, string name, CancellationToken ct = default);
}

namespace Erp.Domain.Entities;

/// <summary>Consumer-side idempotency record: one row per integration event already applied.</summary>
public class ProcessedEvent
{
    public string EventId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime ProcessedAtUtc { get; set; } = DateTime.UtcNow;
}

namespace Erp.Application.Common.Interfaces;

/// <summary>Applies an integration event that arrived from the broker, exactly once.</summary>
public interface IIntegrationEventProcessor
{
    Task<bool> ProcessAsync(string eventName, string payload, CancellationToken ct = default);
}

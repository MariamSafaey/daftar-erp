using Erp.Application.Common.Interfaces;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Persistence;

public class ProcessedEventStore : IProcessedEventStore
{
    private readonly AppDbContext _context;

    public ProcessedEventStore(AppDbContext context) => _context = context;

    public Task<bool> ExistsAsync(string eventId, CancellationToken ct = default) =>
        _context.ProcessedEvents.AnyAsync(e => e.EventId == eventId, ct);

    public async Task AddAsync(string eventId, string name, CancellationToken ct = default)
    {
        if (await ExistsAsync(eventId, ct)) return;

        _context.ProcessedEvents.Add(new ProcessedEvent { EventId = eventId, Name = name });
        await _context.SaveChangesAsync(ct);
    }
}

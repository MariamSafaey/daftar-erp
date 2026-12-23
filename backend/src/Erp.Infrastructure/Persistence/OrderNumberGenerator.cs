using System.Text.Json;
using Erp.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Persistence;

/// <summary>
/// Order numbers from a database sequence, never from "read the last one and add one".
///
/// On SQL Server the number comes from <c>NEXT VALUE FOR OrderNumbers</c>. A sequence is incremented by
/// the engine under its own latch, so two concurrent callers are serialised by the database and cannot
/// receive the same value: the collision is impossible, not merely unlikely. The sequence is not part of
/// the caller's transaction, so a rolled-back order burns a number and leaves a gap. Gaps are fine;
/// duplicates are not.
///
/// Providers without sequences (the in-memory provider used in development, and SQLite in the
/// concurrency tests) fall back to a process-wide counter. That is unique inside one process, which is
/// all those providers can promise; SQL Server is the supported production provider and uses the
/// sequence.
/// </summary>
public class OrderNumberGenerator : IOrderNumberGenerator
{
    /// <summary>Name of the SQL Server sequence. Created by the AddConcurrencyGuards migration.</summary>
    public const string SequenceName = "OrderNumbers";

    private static long _localCounter;

    private readonly AppDbContext _db;
    private readonly TimeProvider _clock;
    private readonly ILogger<OrderNumberGenerator> _logger;

    public OrderNumberGenerator(AppDbContext db, TimeProvider clock, ILogger<OrderNumberGenerator> logger)
    {
        _db = db;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>
    /// Moves the in-process counter forward after data was seeded with numbers of its own, so the first order
    /// created afterwards cannot reuse one. Only the providers without sequences need it; SQL Server is moved
    /// with ALTER SEQUENCE by the seeder instead.
    /// </summary>
    public static void AdvanceLocalCounter(long to)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref _localCounter);
            if (current >= to) return;
        } while (Interlocked.CompareExchange(ref _localCounter, to, current) != current);
    }

    public async Task<string> NextAsync(CancellationToken ct = default)
    {
        var prefix = $"ORD-{_clock.GetUtcNow():yyyyMM}-";
        var next = await NextValueAsync(ct);
        return prefix + next.ToString("00000");
    }

    private async Task<long> NextValueAsync(CancellationToken ct)
    {
        if (_db.Database.IsSqlServer())
        {
            // A raw command, not SqlQueryRaw: EF wraps a queryable in a derived table, and SQL Server
            // refuses NEXT VALUE FOR inside one ("not allowed in ... derived tables"). The statement is
            // executed as written instead, on the context's own connection so it joins the caller's
            // transaction when there is one.
            var connection = _db.Database.GetDbConnection();
            var opened = connection.State != System.Data.ConnectionState.Open;
            if (opened) await _db.Database.OpenConnectionAsync(ct);

            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = $"SELECT CAST(NEXT VALUE FOR [{SequenceName}] AS bigint)";
                command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
                var value = await command.ExecuteScalarAsync(ct);
                return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
            }
            finally
            {
                if (opened) await _db.Database.CloseConnectionAsync();
            }
        }

        _logger.LogDebug("Order numbers come from an in-process counter because the provider has no sequences");
        return Interlocked.Increment(ref _localCounter);
    }
}

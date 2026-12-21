using System.Collections.Concurrent;
using System.Linq.Expressions;
using Erp.Application.Common.Interfaces;
using Erp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Persistence.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _context;
    private readonly ConcurrentDictionary<Type, object> _repositories = new();

    public UnitOfWork(AppDbContext context) => _context = context;

    public IRepository<T> Repository<T>() where T : BaseEntity =>
        (IRepository<T>)_repositories.GetOrAdd(typeof(T), _ => new Repository<T>(_context));

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
    {
        if (!_context.Database.IsRelational())
        {
            await operation(ct);
            return;
        }

        // EnableRetryOnFailure installs SqlServerRetryingExecutionStrategy, and EF refuses a
        // user-initiated transaction outside it. Running the transaction as the strategy's unit of work
        // keeps the retry behaviour the provider was configured with and makes the whole operation
        // retriable, instead of the transaction being rejected outright.
        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                await operation(ct);
                await transaction.CommitAsync(ct);
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        });
    }

    public async Task<int> HardDeleteAsync<T>(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
        where T : BaseEntity
    {
        var set = _context.Set<T>();

        if (_context.Database.IsRelational())
            return await set.Where(predicate).ExecuteDeleteAsync(ct);

        var rows = await set.Where(predicate).ToListAsync(ct);
        set.RemoveRange(rows);
        return await _context.SaveChangesAsync(ct);
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
    {
        if (!_context.Database.IsRelational())
        {
            return await operation(ct);
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                var result = await operation(ct);
                await transaction.CommitAsync(ct);
                return result;
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        });
    }
}

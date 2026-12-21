using System.Linq.Expressions;
using Erp.Application.Common.Interfaces;
using Erp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Persistence.Repositories;

public class Repository<T> : IRepository<T> where T : BaseEntity
{
    private readonly AppDbContext _context;
    private readonly DbSet<T> _set;

    public Repository(AppDbContext context)
    {
        _context = context;
        _set = context.Set<T>();
    }

    public IQueryable<T> Query() => _set.AsQueryable();

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        _set.FirstOrDefaultAsync(e => e.Id == id, ct);

    public Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default) =>
        _set.FirstOrDefaultAsync(predicate, ct);

    public Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default) =>
        _set.AnyAsync(predicate, ct);

    public Task<int> CountAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default) =>
        predicate is null ? _set.CountAsync(ct) : _set.CountAsync(predicate, ct);

    public Task AddAsync(T entity, CancellationToken ct = default) => _set.AddAsync(entity, ct).AsTask();

    public Task AddRangeAsync(IEnumerable<T> entities, CancellationToken ct = default) =>
        _set.AddRangeAsync(entities, ct);

    /// <summary>
    /// Marks an existing row as changed. A row added in this unit of work stays Added: calling
    /// DbSet.Update on it would turn the pending INSERT into an UPDATE of a row that is not there yet,
    /// which is how a first-ever stock row in a warehouse used to fail on a real database.
    /// </summary>
    public void Update(T entity)
    {
        var entry = _context.Entry(entity);

        switch (entry.State)
        {
            case EntityState.Added:
            case EntityState.Modified:
                return;
            case EntityState.Detached:
                _set.Update(entity);
                return;
            default:
                entry.State = EntityState.Modified;
                return;
        }
    }

    /// <summary>Soft delete: the context turns the delete into IsDeleted = true inside SaveChanges.</summary>
    public void Remove(T entity) => _set.Remove(entity);
}

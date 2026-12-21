using Erp.Domain.Common;

namespace Erp.Application.Common.Interfaces;

public interface IUnitOfWork
{
    IRepository<T> Repository<T>() where T : BaseEntity;
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Runs the operation inside a database transaction when the provider supports one.</summary>
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default);

    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default);

    /// <summary>Physical delete for retention jobs (expired tokens, old audit rows). Not a soft delete.</summary>
    Task<int> HardDeleteAsync<T>(System.Linq.Expressions.Expression<Func<T, bool>> predicate, CancellationToken ct = default)
        where T : BaseEntity;
}

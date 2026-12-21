using Erp.Domain.Entities;

namespace Erp.Application.Common.Interfaces;

/// <summary>Reads the identity graph (roles and permissions) for a user without leaking EF into controllers.</summary>
public interface IIdentityReadService
{
    Task<User?> GetUserWithPermissionsAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetPermissionsAsync(Guid userId, CancellationToken ct = default);
}

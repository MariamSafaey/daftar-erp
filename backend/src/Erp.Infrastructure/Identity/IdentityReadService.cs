using Erp.Application.Common.Interfaces;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Identity;

public class IdentityReadService : IIdentityReadService
{
    private readonly IUnitOfWork _uow;

    public IdentityReadService(IUnitOfWork uow) => _uow = uow;

    public Task<User?> GetUserWithPermissionsAsync(Guid userId, CancellationToken ct = default) =>
        _uow.Repository<User>().Query()
            .AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

    public async Task<IReadOnlyList<string>> GetPermissionsAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await GetUserWithPermissionsAsync(userId, ct);
        if (user is null) return Array.Empty<string>();

        return user.UserRoles
            .SelectMany(ur => ur.Role?.RolePermissions ?? Enumerable.Empty<RolePermission>())
            .Select(rp => rp.Permission?.Code ?? string.Empty)
            .Where(code => code.Length > 0)
            .Distinct()
            .OrderBy(code => code)
            .ToList();
    }
}

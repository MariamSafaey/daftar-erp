using System.Linq.Expressions;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Users;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Application.Services;

public class UserService : IUserService
{
    private static readonly Dictionary<string, Expression<Func<User, object>>> Sortable = new()
    {
        ["email"] = u => u.Email,
        ["fullname"] = u => u.FullName,
        ["createdat"] = u => u.CreatedAt,
        ["lastlogin"] = u => u.LastLoginAtUtc!
    };

    private readonly IUnitOfWork _uow;
    private readonly IPasswordHasher _hasher;
    private readonly ICurrentUserService _currentUser;
    private readonly SecurityOptions _security;
    private readonly TimeProvider _clock;
    private readonly ILogger<UserService> _logger;

    public UserService(
        IUnitOfWork uow,
        IPasswordHasher hasher,
        ICurrentUserService currentUser,
        IOptions<SecurityOptions> security,
        TimeProvider clock,
        ILogger<UserService> logger)
    {
        _uow = uow;
        _hasher = hasher;
        _currentUser = currentUser;
        _security = security.Value;
        _clock = clock;
        _logger = logger;
    }

    public async Task<PagedResult<UserDto>> GetPagedAsync(UserQuery query, CancellationToken ct = default)
    {
        IQueryable<User> users = _uow.Repository<User>().Query()
            .AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            users = users.Where(u => u.Email.ToLower().Contains(term) || u.FullName.ToLower().Contains(term));
        }

        if (query.IsActive.HasValue)
            users = users.Where(u => u.IsActive == query.IsActive.Value);

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var role = query.Role.Trim();
            users = users.Where(u => u.UserRoles.Any(ur => ur.Role!.Name == role));
        }

        users = users.ApplySort(query, Sortable, u => u.Email);
        return await users.ToPagedResultAsync(query, ToDto, ct);
    }

    public async Task<UserDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, tracking: false, ct) ?? throw new NotFoundException("User", id);
        return ToDto(user);
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct = default)
    {
        IdentityRules.EnsureValidEmail(request.Email);
        IdentityRules.EnsureValidPassword(request.Password);
        IdentityRules.EnsureValidName(request.FullName, nameof(request.FullName));

        var email = IdentityRules.NormaliseEmail(request.Email);
        if (await _uow.Repository<User>().ExistsAsync(u => u.Email == email, ct))
            throw new ConflictException("An account with this email already exists.");

        var roles = await ResolveRolesAsync(request.Roles, ct);
        var user = new User
        {
            Email = email,
            FullName = request.FullName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            PasswordHash = _hasher.Hash(request.Password),
            IsActive = true
        };

        foreach (var role in roles)
            user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, Role = role });

        await _uow.Repository<User>().AddAsync(user, ct);
        await _uow.SaveChangesAsync(ct);

        _logger.LogInformation("User {UserId} created with roles {Roles}", user.Id, string.Join(',', roles.Select(r => r.Name)));
        return ToDto(user);
    }

    public async Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default)
    {
        IdentityRules.EnsureValidName(request.FullName, nameof(request.FullName));

        var user = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("User", id);

        if (!request.IsActive && _currentUser.UserId == id)
            throw new ConflictException("You cannot deactivate your own account.");

        user.FullName = request.FullName.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        user.IsActive = request.IsActive;

        _uow.Repository<User>().Update(user);
        await _uow.SaveChangesAsync(ct);
        return ToDto(user);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (_currentUser.UserId == id)
            throw new ConflictException("You cannot delete your own account.");

        var user = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("User", id);

        _uow.Repository<User>().Remove(user);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("User {UserId} soft-deleted by {Actor}", id, _currentUser.UserId);
    }

    public async Task<UserDto> AssignRolesAsync(Guid id, AssignRolesRequest request, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("User", id);
        var roles = await ResolveRolesAsync(request.Roles, ct);

        user.UserRoles.Clear();
        foreach (var role in roles)
            user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, Role = role });

        _uow.Repository<User>().Update(user);
        await _uow.SaveChangesAsync(ct);
        return ToDto(user);
    }

    public async Task<UserDto> LockAsync(Guid id, int? minutes, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("User", id);
        if (_currentUser.UserId == id)
            throw new ConflictException("You cannot lock your own account.");

        user.Lock(_clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(minutes ?? _security.LockoutMinutes));
        _uow.Repository<User>().Update(user);
        await _uow.SaveChangesAsync(ct);
        return ToDto(user);
    }

    public async Task<UserDto> UnlockAsync(Guid id, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("User", id);

        user.Unlock();
        _uow.Repository<User>().Update(user);
        await _uow.SaveChangesAsync(ct);
        return ToDto(user);
    }

    private Task<User?> LoadAsync(Guid id, bool tracking, CancellationToken ct)
    {
        IQueryable<User> query = _uow.Repository<User>().Query()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission);

        if (!tracking) query = query.AsNoTracking();
        return query.FirstOrDefaultAsync(u => u.Id == id, ct);
    }

    private async Task<List<Role>> ResolveRolesAsync(IReadOnlyList<string>? names, CancellationToken ct)
    {
        if (names is null || names.Count == 0) return new List<Role>();

        var wanted = names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var all = await _uow.Repository<Role>().Query().ToListAsync(ct);

        var missing = wanted.Where(w => all.All(r => !string.Equals(r.Name, w, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0)
            throw new ValidationAppException(new Dictionary<string, string[]>
            {
                ["roles"] = new[] { $"Unknown role(s): {string.Join(", ", missing)}." }
            });

        return all.Where(r => wanted.Any(w => string.Equals(w, r.Name, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    internal static UserDto ToDto(User user) => new(
        user.Id,
        user.Email,
        user.FullName,
        user.PhoneNumber,
        user.IsActive,
        user.IsLockedOut(DateTime.UtcNow),
        user.LockoutEndUtc,
        user.LastLoginAtUtc,
        user.CreatedAt,
        IdentityRules.RolesOf(user),
        IdentityRules.PermissionsOf(user));
}

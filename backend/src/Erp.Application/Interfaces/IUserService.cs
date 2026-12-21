using Erp.Application.Common.Models;
using Erp.Application.DTOs.Users;

namespace Erp.Application.Interfaces;

public interface IUserService
{
    Task<PagedResult<UserDto>> GetPagedAsync(UserQuery query, CancellationToken ct = default);
    Task<UserDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct = default);
    Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<UserDto> AssignRolesAsync(Guid id, AssignRolesRequest request, CancellationToken ct = default);
    Task<UserDto> LockAsync(Guid id, int? minutes, CancellationToken ct = default);
    Task<UserDto> UnlockAsync(Guid id, CancellationToken ct = default);
}

namespace Erp.Application.Common.Interfaces;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    string? Email { get; }
    bool IsAuthenticated { get; }
    string? IpAddress { get; }
    string? TraceId { get; }
    /// <summary>The caller's role names, from the token. Scope questions (whose orders, whose branch) are
    /// answered by role, because a permission says what may be done, never to whom.</summary>
    IReadOnlyCollection<string> Roles { get; }
    IReadOnlyCollection<string> Permissions { get; }
    bool HasPermission(string permission);
}

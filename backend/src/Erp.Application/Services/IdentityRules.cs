using Erp.Domain.Entities;
using Erp.Domain.Exceptions;

namespace Erp.Application.Services;

/// <summary>Small shared rules for identity: password policy, email normalisation, DTO shaping.</summary>
internal static class IdentityRules
{
    public static string NormaliseEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static void EnsureValidEmail(string? email)
    {
        var normalised = NormaliseEmail(email);
        if (string.IsNullOrWhiteSpace(normalised) || !normalised.Contains('@') || normalised.Length > 256)
            throw new ValidationAppException(new Dictionary<string, string[]>
            {
                [nameof(email)] = new[] { "A valid email address is required." }
            });
    }

    public static void EnsureValidPassword(string? password)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            errors.Add("Password must be at least 8 characters long.");
        else
        {
            if (!password.Any(char.IsLetter)) errors.Add("Password must contain a letter.");
            if (!password.Any(char.IsDigit)) errors.Add("Password must contain a digit.");
        }

        if (errors.Count > 0)
            throw new ValidationAppException(new Dictionary<string, string[]>
            {
                ["password"] = errors.ToArray()
            });
    }

    public static void EnsureValidName(string? name, string field)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2)
            throw new ValidationAppException(new Dictionary<string, string[]>
            {
                [field] = new[] { $"{field} is required (at least 2 characters)." }
            });
    }

    public static IReadOnlyList<string> RolesOf(User user) =>
        user.UserRoles.Select(ur => ur.Role?.Name ?? string.Empty).Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList();

    public static IReadOnlyList<string> PermissionsOf(User user) =>
        user.UserRoles
            .SelectMany(ur => ur.Role?.RolePermissions ?? Enumerable.Empty<RolePermission>())
            .Select(rp => rp.Permission?.Code ?? string.Empty)
            .Where(c => c.Length > 0)
            .Distinct()
            .OrderBy(c => c)
            .ToList();
}

using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Auth;
using Erp.Domain.Approvals;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Erp.Application.Common.Approvals;

/// <summary>
/// Reads the approval ladder and each user's ceiling out of the database on every call. Nothing is cached
/// and no role name is hardcoded: editing a ceiling on the roles screen changes the very next decision, and
/// a company that inserts its own rung between two seeded ones has it picked up with no code change.
/// </summary>
public static class ApprovalPolicyReader
{
    /// <summary>Every role that takes part in escalation, lowest rung first.</summary>
    public static async Task<IReadOnlyList<ApprovalCeiling>> LadderAsync(
        IUnitOfWork uow, CancellationToken ct = default)
    {
        var roles = await uow.Repository<Role>().Query()
            .AsNoTracking()
            .Where(r => r.ApprovalLevel > 0)
            .OrderBy(r => r.ApprovalLevel).ThenBy(r => r.Name)
            .Select(r => new
            {
                r.Name,
                r.ApprovalLevel,
                r.MaxDiscountPercent,
                r.MaxOrderTotal,
                CanDecide = r.RolePermissions.Any(rp => rp.Permission!.Code == Permissions.Approvals.Decide)
            })
            .ToListAsync(ct);

        return roles
            .Select(r => new ApprovalCeiling(r.Name, r.ApprovalLevel, r.MaxDiscountPercent, r.MaxOrderTotal, r.CanDecide))
            .ToList();
    }

    /// <summary>
    /// The ceiling the user acts under, with the configured discount threshold standing in when their roles
    /// carry no ceiling at all, so an unconfigured account cannot grant itself an unlimited discount.
    /// </summary>
    public static async Task<ApprovalCeiling> CeilingForUserAsync(
        IUnitOfWork uow, Guid userId, ApprovalOptions options, CancellationToken ct = default)
    {
        var ceilings = await CeilingsOfAsync(uow, userId, ct);

        return Aggregate(ceilings)
               ?? new ApprovalCeiling("this account's role", 0, options.DiscountThresholdPercent, null);
    }

    /// <summary>
    /// The user's own ceiling, for the payload their client reads. Null when they have no ceiling to report:
    /// no role at all, no role with a ceiling configured, or a role that is unlimited (the general manager
    /// and the administrators), because there is nothing to show them.
    /// </summary>
    public static async Task<ApprovalCeiling?> OwnCeilingAsync(
        IUnitOfWork uow, Guid userId, CancellationToken ct = default) =>
        Aggregate(await CeilingsOfAsync(uow, userId, ct));

    /// <summary>
    /// The most permissive combination across a set of roles: the highest rung, and the widest limit on each
    /// dimension. A second role must never narrow what the first one already allows. Null when none of the
    /// roles carries a ceiling or sits on a rung, which means there is nothing to report.
    /// </summary>
    public static ApprovalCeiling? Aggregate(IReadOnlyCollection<ApprovalCeiling> ceilings)
    {
        var configured = ceilings.Where(c => c.ApprovalLevel > 0 || c.HasCeiling).ToList();
        if (configured.Count == 0) return null;

        var level = configured.Max(c => c.ApprovalLevel);
        var widest = configured.Where(c => c.ApprovalLevel == level).ToList();
        var label = string.Join(" / ", widest.Select(c => c.Label).Distinct(StringComparer.OrdinalIgnoreCase));

        var discount = widest.Any(c => c.MaxDiscountPercent is null)
            ? (decimal?)null
            : widest.Max(c => c.MaxDiscountPercent!.Value);

        var total = widest.Any(c => c.MaxOrderTotal is null)
            ? (decimal?)null
            : widest.Max(c => c.MaxOrderTotal!.Value);

        return new ApprovalCeiling(label, level, discount, total);
    }

    /// <summary>The ceilings a user holds through their roles, one entry per role.</summary>
    public static async Task<IReadOnlyList<ApprovalCeiling>> CeilingsOfAsync(
        IUnitOfWork uow, Guid userId, CancellationToken ct = default)
    {
        var roles = await uow.Repository<User>().Query()
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .SelectMany(u => u.UserRoles)
            .Select(ur => new
            {
                Name = ur.Role!.Name,
                ur.Role!.ApprovalLevel,
                ur.Role!.MaxDiscountPercent,
                ur.Role!.MaxOrderTotal
            })
            .ToListAsync(ct);

        return roles
            .Select(r => new ApprovalCeiling(r.Name, r.ApprovalLevel, r.MaxDiscountPercent, r.MaxOrderTotal))
            .ToList();
    }

    /// <summary>
    /// The ceilings of a user already loaded with their roles, so signing in costs no extra query.
    /// </summary>
    public static IReadOnlyList<ApprovalCeiling> CeilingsOf(User user) =>
        user.UserRoles
            .Where(ur => ur.Role is not null)
            .Select(ur => new ApprovalCeiling(
                ur.Role!.Name, ur.Role.ApprovalLevel, ur.Role.MaxDiscountPercent, ur.Role.MaxOrderTotal))
            .ToList();

    /// <summary>
    /// The shape the auth payload carries. Null when the caller has no ceiling to see: no role, nothing
    /// configured, or a role that is unlimited.
    /// </summary>
    public static ApprovalCeilingDto? ToOwnCeilingDto(ApprovalCeiling? ceiling) =>
        ceiling is null || !ceiling.HasCeiling
            ? null
            : new ApprovalCeilingDto(
                ceiling.MaxDiscountPercent, ceiling.MaxOrderTotal, ceiling.ApprovalLevel, ceiling.Label);

    /// <summary>The highest rung the user holds. Zero when they are in no ladder at all.</summary>
    public static async Task<int> LevelForUserAsync(
        IUnitOfWork uow, Guid userId, CancellationToken ct = default) =>
        await uow.Repository<User>().Query()
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .SelectMany(u => u.UserRoles)
            .Where(ur => ur.Role!.ApprovalLevel > 0)
            .Select(ur => (int?)ur.Role!.ApprovalLevel)
            .MaxAsync(ct) ?? 0;

    /// <summary>
    /// The roles a request at this level is waiting on: at or above the required rung and actually holding
    /// the decide permission. Feeds both the notification and the "waiting on" field the UI reads.
    /// </summary>
    public static IReadOnlyList<string> DecidingRoleNames(IReadOnlyList<ApprovalCeiling> ladder, int requiredLevel)
    {
        var names = ladder
            .Where(rung => rung.ApprovalLevel >= requiredLevel && rung.CanDecide)
            .OrderBy(rung => rung.ApprovalLevel).ThenBy(rung => rung.Label, StringComparer.OrdinalIgnoreCase)
            .Select(rung => rung.Label)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A database with no ladder configured yet must still notify somebody, or a request would sit
        // invisible. These are the two roles that held the decide permission before ceilings existed.
        return names.Count > 0 ? names : new[] { RoleNames.Admin, RoleNames.BranchManager };
    }

    /// <summary>The lowest role allowed to decide a request at this level, for messages and for the UI.</summary>
    public static string? RoleNameForLevel(IReadOnlyList<ApprovalCeiling> ladder, int requiredLevel) =>
        ladder
            .Where(rung => rung.ApprovalLevel >= requiredLevel && rung.CanDecide)
            .OrderBy(rung => rung.ApprovalLevel).ThenBy(rung => rung.Label, StringComparer.OrdinalIgnoreCase)
            .Select(rung => rung.Label)
            .FirstOrDefault();
}

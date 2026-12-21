using Erp.Domain.Exceptions;

namespace Erp.Domain.Entities;

public class Role : Common.BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystemRole { get; set; }

    /// <summary>
    /// Where this role sits in the approval ladder: a higher level decides more. Zero means the role is not
    /// in the ladder at all, so nothing is ever escalated to it. The ladder is data, not a switch on a role
    /// name, so a company can insert a level between two of the seeded ones.
    /// </summary>
    public int ApprovalLevel { get; set; }

    /// <summary>
    /// The largest discount this role may give on its own, as a percentage of the order subtotal.
    /// Null means no ceiling on this dimension.
    /// </summary>
    public decimal? MaxDiscountPercent { get; set; }

    /// <summary>The largest order total this role may commit on its own. Null means no ceiling on this dimension.</summary>
    public decimal? MaxOrderTotal { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();

    public bool IsInApprovalChain => ApprovalLevel > 0;

    /// <summary>True when at least one dimension is capped. A role capped on neither is unlimited.</summary>
    public bool HasCeiling => MaxDiscountPercent is not null || MaxOrderTotal is not null;

    /// <summary>True when both figures sit inside this role's ceiling, so the role may commit them unaided.</summary>
    public bool CoversOrder(decimal discountPercent, decimal orderTotal) =>
        (MaxDiscountPercent is null || discountPercent <= MaxDiscountPercent) &&
        (MaxOrderTotal is null || orderTotal <= MaxOrderTotal);

    /// <summary>
    /// Sets the ceiling the roles screen edits. Validated here rather than in the service so no other
    /// caller can write a negative ceiling or a discount ceiling above 100 percent.
    /// </summary>
    public void SetCeiling(decimal? maxDiscountPercent, decimal? maxOrderTotal, int approvalLevel)
    {
        if (maxDiscountPercent is < 0m or > 100m)
            throw new DomainException(
                "A discount ceiling must be between 0 and 100 percent.", "invalid_discount_ceiling");

        if (maxOrderTotal is < 0m)
            throw new DomainException("An order total ceiling cannot be negative.", "invalid_order_total_ceiling");

        if (approvalLevel is < 0 or > 1000)
            throw new DomainException("An approval level must be between 0 and 1000.", "invalid_approval_level");

        MaxDiscountPercent = maxDiscountPercent;
        MaxOrderTotal = maxOrderTotal;
        ApprovalLevel = approvalLevel;
    }
}

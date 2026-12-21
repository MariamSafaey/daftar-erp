namespace Erp.Domain.Approvals;

/// <summary>
/// One rung of the approval ladder: what a role may commit on its own and how high it sits. The seeded
/// roles are only defaults; every figure here is read from the role record at the moment of the decision,
/// so editing a ceiling changes behaviour on the next order with no restart and no redeploy.
/// </summary>
public sealed record ApprovalCeiling(
    string Label, int ApprovalLevel, decimal? MaxDiscountPercent, decimal? MaxOrderTotal, bool CanDecide = true)
{
    public bool HasCeiling => MaxDiscountPercent is not null || MaxOrderTotal is not null;

    /// <summary>True when both figures sit inside this ceiling. A null dimension is unlimited.</summary>
    public bool Covers(decimal discountPercent, decimal orderTotal) =>
        (MaxDiscountPercent is null || discountPercent <= MaxDiscountPercent) &&
        (MaxOrderTotal is null || orderTotal <= MaxOrderTotal);
}

/// <summary>
/// Why a request exists, as a stable code plus the facts behind it, so a client renders the sentence in its
/// own language instead of the server writing English into a shared field. <c>ReasonCode</c> is a key the
/// interface translates (order.discount.over_ceiling, stock.adjust.large_correction); <c>Facts</c> are the
/// values that sentence mentions, already formatted for display.
/// </summary>
public sealed record ApprovalDetails(string ReasonCode, IReadOnlyDictionary<string, string?>? Facts = null)
{
    public static ApprovalDetails Manual => new("manual");
}

/// <summary>
/// The answer the order path needs: whether this order needs an approval at all, and the lowest ladder
/// level that is allowed to decide it.
/// </summary>
public sealed record ApprovalRequirement(
    bool RequiresApproval,
    int RequiredApprovalLevel,
    string Reason,
    bool DiscountExceeded = false,
    bool TotalExceeded = false)
{
    public static readonly ApprovalRequirement NotRequired = new(false, 0, string.Empty);
}

/// <summary>
/// Decides whether an order needs an approval and who must give it.
///
/// The rule is the same one the business states: the ceiling comes from the acting user's role, not from one
/// number for everybody. An order inside that role's ceiling goes through untouched. Above it, the request
/// escalates to the lowest rung above the acting role that can still cover the order, and only when no rung
/// covers it does it land on the top of the ladder.
/// </summary>
public static class ApprovalPolicy
{
    public static ApprovalRequirement Evaluate(
        ApprovalCeiling acting,
        decimal discountPercent,
        decimal orderTotal,
        IReadOnlyCollection<ApprovalCeiling> ladder)
    {
        var breaches = new List<string>();
        var discountExceeded = acting.MaxDiscountPercent is not null && discountPercent > acting.MaxDiscountPercent;
        var totalExceeded = acting.MaxOrderTotal is not null && orderTotal > acting.MaxOrderTotal;

        if (discountExceeded)
            breaches.Add(
                $"a discount of {discountPercent:0.##}% is above the {acting.MaxDiscountPercent:0.##}% ceiling for {acting.Label}");

        if (totalExceeded)
            breaches.Add(
                $"an order total of {orderTotal:0.00} is above the {acting.MaxOrderTotal:0.00} ceiling for {acting.Label}");

        if (breaches.Count == 0) return ApprovalRequirement.NotRequired;

        var reason = string.Join("; ", breaches);
        // A rung that does not hold the decide permission is not a rung: escalating to it would park the
        // request in front of somebody the permission system will refuse.
        var above = ladder
            .Where(rung => rung.ApprovalLevel > acting.ApprovalLevel && rung.CanDecide)
            .OrderBy(rung => rung.ApprovalLevel)
            .ToList();

        if (above.Count == 0)
            return new ApprovalRequirement(true, 0, $"{reason}, and no role sits above {acting.Label} to decide it",
                discountExceeded, totalExceeded);

        // The lowest rung that can still cover the order takes it; if none can, the top of the ladder must
        // decide, because an order over every ceiling is a decision for the person at the top, not a reason
        // to let it through.
        var decider = above.FirstOrDefault(rung => rung.Covers(discountPercent, orderTotal));
        if (decider is not null)
            return new ApprovalRequirement(true, decider.ApprovalLevel, $"{reason}; {decider.Label} can decide it",
                discountExceeded, totalExceeded);

        var top = above[^1];
        return new ApprovalRequirement(true, top.ApprovalLevel,
            $"{reason}, which is above every ceiling below the top of the ladder; {top.Label} must decide it",
            discountExceeded, totalExceeded);
    }
}

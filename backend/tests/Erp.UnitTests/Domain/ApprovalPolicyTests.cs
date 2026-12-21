using Erp.Domain.Approvals;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Xunit;

namespace Erp.UnitTests.Domain;

/// <summary>
/// The ceiling rule itself, with no database in the way: a ceiling belongs to a role, an order inside it
/// needs nobody's permission, and an order above it goes to the lowest rung that can still cover it.
/// </summary>
public class ApprovalPolicyTests
{
    // The ladder the company confirmed, as data rather than as names in the code.
    private static readonly ApprovalCeiling Salesperson = new("Salesperson", 10, 5m, 5000m);
    private static readonly ApprovalCeiling BranchManager = new("Branch manager", 20, 15m, 50000m);
    private static readonly ApprovalCeiling GeneralManager = new("General manager", 30, null, null);

    private static readonly ApprovalCeiling[] Ladder = { Salesperson, BranchManager, GeneralManager };

    [Fact]
    public void InsideTheRolesCeiling_NeedsNoApproval()
    {
        var result = ApprovalPolicy.Evaluate(Salesperson, discountPercent: 4m, orderTotal: 4000m, Ladder);

        Assert.False(result.RequiresApproval);
        Assert.Equal(0, result.RequiredApprovalLevel);
    }

    [Fact]
    public void ExactlyOnTheCeiling_IsStillInsideIt()
    {
        var result = ApprovalPolicy.Evaluate(Salesperson, discountPercent: 5m, orderTotal: 5000m, Ladder);

        Assert.False(result.RequiresApproval);
    }

    [Fact]
    public void ADiscountAboveTheCeiling_EscalatesToTheNextRungThatCoversIt()
    {
        var result = ApprovalPolicy.Evaluate(Salesperson, discountPercent: 6m, orderTotal: 940m, Ladder);

        Assert.True(result.RequiresApproval);
        Assert.True(result.DiscountExceeded);
        Assert.False(result.TotalExceeded);
        Assert.Equal(BranchManager.ApprovalLevel, result.RequiredApprovalLevel);
        Assert.Contains("Salesperson", result.Reason);
    }

    [Fact]
    public void AnOrderTotalAboveTheCeiling_EscalatesEvenWithNoDiscount()
    {
        var result = ApprovalPolicy.Evaluate(Salesperson, discountPercent: 0m, orderTotal: 6000m, Ladder);

        Assert.True(result.RequiresApproval);
        Assert.False(result.DiscountExceeded);
        Assert.True(result.TotalExceeded);
        Assert.Equal(BranchManager.ApprovalLevel, result.RequiredApprovalLevel);
    }

    [Fact]
    public void AboveTheBranchManagersCeiling_EscalatesToTheGeneralManager()
    {
        var result = ApprovalPolicy.Evaluate(BranchManager, discountPercent: 20m, orderTotal: 60000m, Ladder);

        Assert.True(result.RequiresApproval);
        Assert.Equal(GeneralManager.ApprovalLevel, result.RequiredApprovalLevel);
    }

    [Fact]
    public void TheTopOfTheLadder_HasNoCeilingAndNeedsNoApproval()
    {
        var result = ApprovalPolicy.Evaluate(GeneralManager, discountPercent: 60m, orderTotal: 500000m, Ladder);

        Assert.False(result.RequiresApproval);
    }

    [Fact]
    public void AnOrderAboveEveryCeiling_StillNeedsTheTopToDecide()
    {
        var cappedTop = new ApprovalCeiling("Managing director", 30, 20m, 100000m);
        var ladder = new[] { Salesperson, BranchManager, cappedTop };

        var result = ApprovalPolicy.Evaluate(BranchManager, discountPercent: 30m, orderTotal: 200000m, ladder);

        Assert.True(result.RequiresApproval);
        Assert.Equal(cappedTop.ApprovalLevel, result.RequiredApprovalLevel);
        Assert.Contains("Managing director", result.Reason);
    }

    [Fact]
    public void ARungWithoutTheDecidePermission_IsSkipped()
    {
        // A role can sit on the ladder and still not hold approvals.decide; escalating to it would park the
        // request in front of somebody the permission system refuses.
        var cannotDecide = BranchManager with { CanDecide = false };
        var ladder = new[] { Salesperson, cannotDecide, GeneralManager };

        var result = ApprovalPolicy.Evaluate(Salesperson, discountPercent: 6m, orderTotal: 940m, ladder);

        Assert.Equal(GeneralManager.ApprovalLevel, result.RequiredApprovalLevel);
    }

    [Fact]
    public void WithNobodyAboveTheActor_TheRequestCarriesNoLevel()
    {
        var result = ApprovalPolicy.Evaluate(BranchManager, discountPercent: 20m, orderTotal: 6000m,
            new[] { Salesperson, BranchManager });

        Assert.True(result.RequiresApproval);
        Assert.Equal(0, result.RequiredApprovalLevel);
    }

    // ---- the role record itself ----------------------------------------------------------------

    [Fact]
    public void ARoleCoversOnlyWhatFitsInsideBothCeilings()
    {
        var role = new Role { Name = "Cashier", MaxDiscountPercent = 5m, MaxOrderTotal = 5000m };

        Assert.True(role.CoversOrder(5m, 5000m));
        Assert.False(role.CoversOrder(6m, 1000m));
        Assert.False(role.CoversOrder(1m, 5001m));
        Assert.True(role.HasCeiling);
    }

    [Fact]
    public void ARoleWithNoCeilings_CoversEverything()
    {
        var role = new Role { Name = "General manager", ApprovalLevel = 30 };

        Assert.True(role.CoversOrder(100m, 10_000_000m));
        Assert.False(role.HasCeiling);
    }

    [Fact]
    public void SetCeiling_RejectsImpossibleCeilings()
    {
        var role = new Role { Name = "Cashier" };

        Assert.Equal("invalid_discount_ceiling",
            Assert.Throws<DomainException>(() => role.SetCeiling(101m, 5000m, 10)).Code);
        Assert.Equal("invalid_order_total_ceiling",
            Assert.Throws<DomainException>(() => role.SetCeiling(5m, -1m, 10)).Code);
        Assert.Equal("invalid_approval_level",
            Assert.Throws<DomainException>(() => role.SetCeiling(5m, 5000m, -1)).Code);
    }

    [Fact]
    public void SetCeiling_WritesAllThreeFigures()
    {
        var role = new Role { Name = "Cashier" };

        role.SetCeiling(7.5m, 12000m, 15);

        Assert.Equal(7.5m, role.MaxDiscountPercent);
        Assert.Equal(12000m, role.MaxOrderTotal);
        Assert.Equal(15, role.ApprovalLevel);
        Assert.True(role.IsInApprovalChain);
    }
}

/// <summary>The request's own guard: nobody below the frozen rung decides, and nobody decides their own.</summary>
public class ApprovalLevelGuardTests
{
    private static ApprovalRequest Pending(int requiredLevel) => new()
    {
        EntityType = "Order", EntityId = Guid.NewGuid(), Action = "order.total",
        RequestedByUserId = Guid.NewGuid(), RequiredApprovalLevel = requiredLevel
    };

    [Fact]
    public void AReviewerBelowTheRequiredLevel_CannotApprove()
    {
        var request = Pending(requiredLevel: 30);

        var ex = Assert.Throws<DomainException>(() =>
            request.Approve(Guid.NewGuid(), reviewerLevel: 20, comments: "ok", DateTime.UtcNow));

        Assert.Equal("approval_level_insufficient", ex.Code);
        Assert.Equal(ApprovalStatus.Pending, request.Status);
    }

    [Fact]
    public void AReviewerBelowTheRequiredLevel_CannotRejectEither()
    {
        var request = Pending(requiredLevel: 30);

        var ex = Assert.Throws<DomainException>(() =>
            request.Reject(Guid.NewGuid(), reviewerLevel: 10, comments: "no", DateTime.UtcNow));

        Assert.Equal("approval_level_insufficient", ex.Code);
        Assert.Equal(ApprovalStatus.Pending, request.Status);
    }

    [Fact]
    public void AReviewerAtOrAboveTheRequiredLevel_Decides()
    {
        var request = Pending(requiredLevel: 20);
        var reviewer = Guid.NewGuid();

        request.Approve(reviewer, reviewerLevel: 20, comments: "fine", DateTime.UtcNow);

        Assert.Equal(ApprovalStatus.Approved, request.Status);
        Assert.Equal(reviewer, request.ReviewedByUserId);
    }

    [Fact]
    public void ARequestWithNoLevelRequirement_IsDecidedByAnyApprover()
    {
        var request = Pending(requiredLevel: 0);

        request.Approve(Guid.NewGuid(), comments: "ok", DateTime.UtcNow);

        Assert.Equal(ApprovalStatus.Approved, request.Status);
    }

    [Fact]
    public void CanBeDecidedBy_AnswersForTheUi()
    {
        var request = Pending(requiredLevel: 20);
        var reviewer = Guid.NewGuid();

        Assert.True(request.CanBeDecidedBy(reviewer, reviewerLevel: 20));
        Assert.False(request.CanBeDecidedBy(reviewer, reviewerLevel: 10));
        Assert.False(request.CanBeDecidedBy(request.RequestedByUserId, reviewerLevel: 50));
    }
}

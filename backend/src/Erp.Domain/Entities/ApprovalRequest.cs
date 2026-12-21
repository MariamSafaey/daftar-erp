using Erp.Domain.Enums;
using Erp.Domain.Exceptions;

namespace Erp.Domain.Entities;

public class ApprovalRequest : Common.BaseEntity
{
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public Guid RequestedByUserId { get; set; }
    public User? RequestedBy { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public Guid? ReviewedByUserId { get; set; }
    public User? ReviewedBy { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    /// <summary>
    /// What a person typed. Never a sentence the server generated: those live in <see cref="ReasonCode"/>
    /// and <see cref="DetailsJson"/> so the interface can say it in the reader's language.
    /// </summary>
    public string? Comments { get; set; }

    /// <summary>
    /// Why this request exists, as a stable code the client translates. Null on rows raised before reason
    /// codes existed, where <see cref="Comments"/> still holds the server's English sentence.
    /// </summary>
    public string? ReasonCode { get; set; }

    /// <summary>The facts the reason is about, as a JSON object of display-ready strings.</summary>
    public string? DetailsJson { get; set; }
    public string? DecisionComments { get; set; }
    public string? PayloadJson { get; set; }

    /// <summary>
    /// The lowest approval level allowed to decide this request, taken from the ladder at the moment it was
    /// raised. Zero means any holder of the decide permission may decide it. The figure is frozen when the
    /// request is raised on purpose: editing a role's ceiling must not silently move a decision that is
    /// already waiting for someone.
    /// </summary>
    public int RequiredApprovalLevel { get; set; }

    /// <summary>
    /// Optimistic concurrency stamp. Two managers pressing Approve at the same instant must not both apply
    /// the queued action; the loser updates zero rows and is told the request was already decided.
    /// </summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public void Approve(Guid reviewerId, string? comments, DateTime utcNow) =>
        Decide(ApprovalStatus.Approved, reviewerId, reviewerLevel: 0, comments, utcNow);

    public void Approve(Guid reviewerId, int reviewerLevel, string? comments, DateTime utcNow) =>
        Decide(ApprovalStatus.Approved, reviewerId, reviewerLevel, comments, utcNow);

    public void Reject(Guid reviewerId, string? comments, DateTime utcNow) =>
        Decide(ApprovalStatus.Rejected, reviewerId, reviewerLevel: 0, comments, utcNow);

    public void Reject(Guid reviewerId, int reviewerLevel, string? comments, DateTime utcNow) =>
        Decide(ApprovalStatus.Rejected, reviewerId, reviewerLevel, comments, utcNow);

    /// <summary>Whether this reviewer is allowed to decide. Mirrors the guards inside <see cref="Decide"/>.</summary>
    public bool CanBeDecidedBy(Guid reviewerId, int reviewerLevel) =>
        Status == ApprovalStatus.Pending &&
        reviewerId != RequestedByUserId &&
        reviewerLevel >= RequiredApprovalLevel;

    private void Decide(ApprovalStatus decision, Guid reviewerId, int reviewerLevel, string? comments, DateTime utcNow)
    {
        if (Status != ApprovalStatus.Pending)
            throw new DomainException(
                $"Approval request was already {Status} and cannot be decided again.", "approval_already_decided");

        if (reviewerId == RequestedByUserId)
            throw new DomainException("A request cannot be decided by the person who raised it.", "self_approval");

        // Fail closed: a caller that does not know the reviewer's level passes 0, which only decides requests
        // that carry no level requirement at all.
        if (reviewerLevel < RequiredApprovalLevel)
            throw new DomainException(
                $"This request needs approval at level {RequiredApprovalLevel} or above; the reviewer is at level {reviewerLevel}.",
                "approval_level_insufficient");

        Status = decision;
        ReviewedByUserId = reviewerId;
        ReviewedAtUtc = utcNow;
        DecisionComments = comments;
    }
}

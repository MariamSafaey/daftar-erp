using Erp.Application.Common.Models;

namespace Erp.Application.DTOs.Governance;

/// <summary>
/// An approval request as the UI sees it. The last three fields answer "who is this waiting on": the level
/// frozen when it was raised, the roles that can decide it now, and whether the caller is one of them.
/// </summary>
public record ApprovalDto(
    Guid Id, string EntityType, Guid EntityId, string Action,
    Guid RequestedByUserId, string RequestedByName, string Status,
    Guid? ReviewedByUserId, string? ReviewedByName, DateTime? ReviewedAtUtc,
    string? Comments, string? DecisionComments, string? PayloadJson, DateTime CreatedAt,
    int RequiredApprovalLevel = 0,
    IReadOnlyList<string>? AwaitingRoles = null,
    bool CanDecide = false,
    string? ReasonCode = null,
    IReadOnlyDictionary<string, string?>? Details = null);

public record CreateApprovalRequest(string EntityType, Guid EntityId, string Action, string? Comments, string? PayloadJson);

public record DecideApprovalRequest(string? Comments);

public class ApprovalQuery : PaginationParams
{
    public string? Status { get; set; }
    public string? EntityType { get; set; }
    public Guid? RequestedByUserId { get; set; }

    /// <summary>Only the pending requests this caller is allowed to decide, for an approver's own inbox.</summary>
    public bool? AwaitingMe { get; set; }
}

/// <summary>
/// One field a change touched. <c>Field</c> is a stable camelCase key (lastLoginAtUtc, unitPrice) meant to be
/// translated by the client, never printed as it stands. The English label for the same key comes from
/// <see cref="AuditFieldDto"/>, for a locale that has no translation yet.
/// </summary>
public record AuditChangeDto(string Field, string? OldValue, string? NewValue);

public record AuditLogDto(
    Guid Id, Guid? UserId, string Action, string EntityName, string? EntityId,
    string? OldValuesJson, string? NewValuesJson, string? IpAddress, string? TraceId, DateTime Timestamp,
    IReadOnlyList<AuditChangeDto>? Changes = null);

/// <summary>A field the audit trail can record: the key to translate, and an English fallback label.</summary>
public record AuditFieldDto(string Key, string Label);

/// <summary>One audited entity and every field that can appear in its audit rows.</summary>
public record AuditEntityFieldsDto(string Entity, IReadOnlyList<AuditFieldDto> Fields);

public class AuditLogQuery : PaginationParams
{
    public string? EntityName { get; set; }
    public string? EntityId { get; set; }
    public Guid? UserId { get; set; }
    public string? Action { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public record NotificationDto(
    Guid Id, string Title, string Body, string Type, bool IsRead, DateTime CreatedAt, DateTime? ReadAtUtc,
    string? ReasonCode = null, IReadOnlyDictionary<string, string?>? Details = null);

public class NotificationQuery : PaginationParams
{
    public bool? UnreadOnly { get; set; }
}

using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Domain.Approvals;
using Erp.Domain.Enums;

namespace Erp.Application.Interfaces;

public interface IApprovalService
{
    Task<PagedResult<ApprovalDto>> GetPagedAsync(ApprovalQuery query, CancellationToken ct = default);
    Task<ApprovalDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<ApprovalDto> CreateAsync(CreateApprovalRequest request, CancellationToken ct = default);

    /// <summary>
    /// Raises a request that carries the approval level allowed to decide it, so the notification goes to
    /// the right rung of the ladder and a reviewer below that rung is refused. <paramref name="details"/>
    /// carries why it exists as a code plus its facts, so the interface renders the sentence in its own
    /// language and <paramref name="comments"/> stays what a person actually typed.
    /// </summary>
    Task<ApprovalDto> RequestAsync(
        string entityType, Guid entityId, string action, string? payloadJson, string? comments,
        Guid requestedByUserId, ApprovalRequirement requirement, ApprovalDetails? details = null,
        CancellationToken ct = default);

    Task<ApprovalDto> ApproveAsync(Guid id, DecideApprovalRequest request, CancellationToken ct = default);
    Task<ApprovalDto> RejectAsync(Guid id, DecideApprovalRequest request, CancellationToken ct = default);
}

public interface IAuditQueryService
{
    Task<PagedResult<AuditLogDto>> GetPagedAsync(AuditLogQuery query, CancellationToken ct = default);

    /// <summary>
    /// Every audited entity and field, with a stable key to translate. The interface reads this instead of
    /// guessing a label from a property name.
    /// </summary>
    Task<IReadOnlyList<AuditEntityFieldsDto>> GetFieldCatalogueAsync(CancellationToken ct = default);
}

public interface INotificationService
{
    /// <summary>
    /// Persists and pushes a notification. <paramref name="reasonCode"/> and <paramref name="details"/> let a
    /// client render the notification in its own language; title and body stay as English text for anything
    /// that consumes them as such.
    /// </summary>
    Task<NotificationDto> SendAsync(
        Guid userId, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default);

    Task<int> SendToRolesAsync(
        IEnumerable<string> roleNames, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default);

    Task<int> SendToBranchAsync(
        Guid branchId, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default);
    Task<PagedResult<NotificationDto>> GetMineAsync(NotificationQuery query, CancellationToken ct = default);
    Task<NotificationDto> MarkReadAsync(Guid id, CancellationToken ct = default);
    Task<int> MarkAllReadAsync(CancellationToken ct = default);
}

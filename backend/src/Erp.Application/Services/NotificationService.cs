using Erp.Application.Common.Approvals;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class NotificationService : INotificationService
{
    private readonly IUnitOfWork _uow;
    private readonly INotificationPublisher _publisher;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _clock;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        IUnitOfWork uow, INotificationPublisher publisher, ICurrentUserService currentUser,
        TimeProvider clock, ILogger<NotificationService> logger)
    {
        _uow = uow;
        _publisher = publisher;
        _currentUser = currentUser;
        _clock = clock;
        _logger = logger;
    }

    public async Task<NotificationDto> SendAsync(
        Guid userId, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default)
    {
        var notification = new Notification
        {
            UserId = userId,
            Title = title.Length > 200 ? title[..200] : title,
            Body = body.Length > 1000 ? body[..1000] : body,
            Type = type,
            ReasonCode = reasonCode,
            DetailsJson = ApprovalDetailsJson.Serialize(details)
        };

        await _uow.Repository<Notification>().AddAsync(notification, ct);
        await _uow.SaveChangesAsync(ct);

        // The row is the record; the push is the fast path. A failed push must not fail the request.
        try
        {
            await _publisher.PublishAsync(notification, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Realtime push failed for notification {NotificationId}", notification.Id);
        }

        return ToDto(notification);
    }

    public async Task<int> SendToRolesAsync(
        IEnumerable<string> roleNames, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default)
    {
        var names = roleNames.Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return 0;

        var userIds = await _uow.Repository<User>().Query().AsNoTracking()
            .Where(u => u.IsActive && u.UserRoles.Any(ur => names.Contains(ur.Role!.Name)))
            .Select(u => u.Id)
            .Distinct()
            .ToListAsync(ct);

        foreach (var userId in userIds)
            await SendAsync(userId, title, body, type, reasonCode, details, ct);

        return userIds.Count;
    }

    public async Task<int> SendToBranchAsync(
        Guid branchId, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default)
    {
        var userIds = await _uow.Repository<Employee>().Query().AsNoTracking()
            .Where(e => e.BranchId == branchId && e.UserId != null && e.IsActive)
            .Select(e => e.UserId!.Value)
            .Distinct()
            .ToListAsync(ct);

        foreach (var userId in userIds)
            await SendAsync(userId, title, body, type, reasonCode, details, ct);

        return userIds.Count;
    }

    public async Task<PagedResult<NotificationDto>> GetMineAsync(NotificationQuery query, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");

        IQueryable<Notification> notifications = _uow.Repository<Notification>().Query().AsNoTracking()
            .Where(n => n.UserId == userId);

        if (query.UnreadOnly == true) notifications = notifications.Where(n => !n.IsRead);

        notifications = notifications.OrderByDescending(n => n.CreatedAt);
        return await notifications.ToPagedResultAsync(query, ToDto, ct);
    }

    public async Task<NotificationDto> MarkReadAsync(Guid id, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");

        var notification = await _uow.Repository<Notification>().GetByIdAsync(id, ct)
                           ?? throw new NotFoundException("Notification", id);

        if (notification.UserId != userId)
            throw new ForbiddenException("That notification belongs to another user.");

        notification.MarkRead(_clock.GetUtcNow().UtcDateTime);
        _uow.Repository<Notification>().Update(notification);
        await _uow.SaveChangesAsync(ct);

        return ToDto(notification);
    }

    public async Task<int> MarkAllReadAsync(CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");
        var now = _clock.GetUtcNow().UtcDateTime;

        var unread = await _uow.Repository<Notification>().Query()
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(ct);

        foreach (var notification in unread)
        {
            notification.MarkRead(now);
            _uow.Repository<Notification>().Update(notification);
        }

        if (unread.Count > 0) await _uow.SaveChangesAsync(ct);
        return unread.Count;
    }

    private static NotificationDto ToDto(Notification notification) => new(
        notification.Id, notification.Title, notification.Body, notification.Type.ToString(),
        notification.IsRead, notification.CreatedAt, notification.ReadAtUtc,
        notification.ReasonCode, ApprovalDetailsJson.Parse(notification.DetailsJson));
}

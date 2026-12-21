using Asp.Versioning;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/notifications")]
[Authorize]
[Produces("application/json")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notifications;

    public NotificationsController(INotificationService notifications) => _notifications = notifications;

    /// <summary>The signed-in user's own inbox; no permission is required beyond being signed in.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<NotificationDto>>> GetMine([FromQuery] NotificationQuery query, CancellationToken ct) =>
        Ok(await _notifications.GetMineAsync(query, ct));

    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult<NotificationDto>> MarkRead(Guid id, CancellationToken ct) =>
        Ok(await _notifications.MarkReadAsync(id, ct));

    [HttpPost("read-all")]
    public async Task<ActionResult<object>> MarkAllRead(CancellationToken ct) =>
        Ok(new { marked = await _notifications.MarkAllReadAsync(ct) });
}

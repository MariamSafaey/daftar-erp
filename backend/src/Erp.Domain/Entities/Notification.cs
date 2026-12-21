using Erp.Domain.Enums;

namespace Erp.Domain.Entities;

public class Notification : Common.BaseEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public NotificationType Type { get; set; } = NotificationType.Info;

    /// <summary>
    /// Why this notification exists, as a stable code the client translates, plus the facts behind it. Title
    /// and body stay as the English text a text consumer can use; a client that renders its own language
    /// reads these two instead of parsing the sentence.
    /// </summary>
    public string? ReasonCode { get; set; }

    public string? DetailsJson { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAtUtc { get; set; }

    public void MarkRead(DateTime utcNow)
    {
        if (IsRead) return;
        IsRead = true;
        ReadAtUtc = utcNow;
    }
}

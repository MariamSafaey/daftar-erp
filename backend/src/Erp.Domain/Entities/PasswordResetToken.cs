namespace Erp.Domain.Entities;

public class PasswordResetToken : Common.BaseEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }

    public bool IsUsable(DateTime utcNow) => UsedAtUtc is null && ExpiresAtUtc > utcNow;
}

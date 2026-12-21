namespace Erp.Domain.Entities;

public class User : Common.BaseEntity
{
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public bool IsActive { get; set; } = true;
    public int AccessFailedCount { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    public bool IsLockedOut(DateTime utcNow) => LockoutEndUtc.HasValue && LockoutEndUtc.Value > utcNow;

    public void RegisterSuccessfulLogin(DateTime utcNow)
    {
        AccessFailedCount = 0;
        LockoutEndUtc = null;
        LastLoginAtUtc = utcNow;
    }

    /// <summary>Counts a failed attempt and locks the account once the threshold is reached.</summary>
    public bool RegisterFailedLogin(DateTime utcNow, int maxAttempts, TimeSpan lockoutDuration)
    {
        AccessFailedCount++;
        if (AccessFailedCount < maxAttempts) return false;

        LockoutEndUtc = utcNow.Add(lockoutDuration);
        AccessFailedCount = 0;
        return true;
    }

    public void Lock(DateTime utcNow, TimeSpan duration) => LockoutEndUtc = utcNow.Add(duration);

    public void Unlock()
    {
        LockoutEndUtc = null;
        AccessFailedCount = 0;
    }
}

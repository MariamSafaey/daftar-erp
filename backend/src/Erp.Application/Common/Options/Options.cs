namespace Erp.Application.Common.Options;

public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "erp-api";
    public string Audience { get; set; } = "erp-clients";
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
}

public class SecurityOptions
{
    public const string SectionName = "Security";

    public int MaxFailedLoginAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int PasswordResetTokenMinutes { get; set; } = 30;

    /// <summary>
    /// Off by default in every environment. When true, POST /auth/forgot-password returns the reset token in
    /// the response body instead of only logging that delivery is not configured, which is what makes the
    /// flow usable without an email provider. It is a deliberate opt-in, not a Development default, and the
    /// API refuses to start with it on outside Development.
    /// </summary>
    public bool ExposeResetTokenInResponse { get; set; }
}

public class ApprovalOptions
{
    public const string SectionName = "Approvals";

    public int StockAdjustmentThreshold { get; set; } = 50;
    public int DiscountThresholdPercent { get; set; } = 10;
    public bool CancelAfterConfirmationRequiresApproval { get; set; } = true;
}

public class RedisOptions
{
    public const string SectionName = "Redis";

    public string ConnectionString { get; set; } = "localhost:6379";
    public bool Enabled { get; set; } = true;
    public int DefaultTtlMinutes { get; set; } = 10;
}

public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
    public string Exchange { get; set; } = "erp.events";
    public bool Enabled { get; set; } = true;
}

public class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>"SqlServer" or "InMemory". InMemory exists so the API starts without Docker on a dev machine.</summary>
    public string Provider { get; set; } = "SqlServer";
    public string? InMemoryName { get; set; }
}

/// <summary>
/// Sales reporting settings. The business day is measured in this time zone, so a sale recorded at
/// 01:00 Cairo time belongs to that Cairo day even though its UTC timestamp still says yesterday.
/// </summary>
public class ReportOptions
{
    public const string SectionName = "Reports";

    /// <summary>IANA id of the zone the business day is measured in. Cairo is the default.</summary>
    public string TimeZoneId { get; set; } = "Africa/Cairo";
}

public class SeedOptions
{
    public const string SectionName = "Seed";

    public bool Enabled { get; set; } = true;
    public string AdminEmail { get; set; } = "admin@erp.local";
    public string AdminPassword { get; set; } = "ChangeMe-Development-Only-1";
    public string AdminFullName { get; set; } = "System Administrator";
    public bool DemoData { get; set; } = true;

    /// <summary>
    /// How many days of trading history the demo company gets. The orders are spread over this window with a
    /// weekday shape, so the dashboard charts and the reports have something to draw.
    /// </summary>
    public int DemoHistoryDays { get; set; } = 30;

    /// <summary>
    /// Replaces the demo company's trading data (orders, lines, payments, stock movements, approval requests)
    /// and reseeds it. Off by default: it deletes rows. Accounts, roles, branches, customers, products and
    /// stock on hand are not touched, and it is refused outside Development unless asked for explicitly.
    /// </summary>
    public bool DemoReset { get; set; } = false;
}

public class HangfireOptions
{
    public const string SectionName = "Hangfire";

    public bool Enabled { get; set; } = true;
    public int WorkerCount { get; set; } = 2;

    /// <summary>Development convenience: open the dashboard without a JWT. Never enable outside Development.</summary>
    public bool DashboardOpenInDevelopment { get; set; } = true;
}

public class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int GlobalPermitLimitPerMinute { get; set; } = 100;
    public int WritePermitLimitPerMinute { get; set; } = 30;
    public int AuthPermitLimitPerFiveMinutes { get; set; } = 5;
}

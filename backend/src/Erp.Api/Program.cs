using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Hangfire;
using Hangfire.Dashboard;
using Erp.Api.Middleware;
using Erp.Api.Hubs;
using Erp.Api.Notifications;
using Erp.Api.Security;
using Erp.Api.Services;
using Erp.Application;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Infrastructure;
using Erp.Infrastructure.BackgroundJobs;
using Erp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, _, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/erp-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14));

builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<INotificationPublisher, SignalRNotificationPublisher>();
builder.Services.AddScoped<IOrderRealtimeNotifier, SignalROrderNotifier>();
builder.Services.AddSignalR();

// ---- authentication -------------------------------------------------------
var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.SigningKey) || jwt.SigningKey.Length < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters. Set it in configuration or user-secrets.");

// The placeholder published in appsettings.json is 43 characters, so a length check would wave it through.
// Refuse it by name: a clone must not sign tokens with a key the whole internet can read.
if (jwt.SigningKey is "REPLACE_WITH_A_RANDOM_SECRET_AT_LEAST_32_CHARS"
    or "development-only-signing-key-change-me-please-32+chars")
    throw new InvalidOperationException("Jwt:SigningKey is still the placeholder published in the repository. Set a real secret.");

// appsettings.Development.json carries a local key so `dotnet run` works with nothing installed. It is in
// the repository, so it may sign tokens in Development only.
const string localDevelopmentSigningKey = "local-development-signing-key-not-for-production-0123456789";
if (!builder.Environment.IsDevelopment() && jwt.SigningKey == localDevelopmentSigningKey)
    throw new InvalidOperationException(
        "Jwt:SigningKey is the local development key from appsettings.Development.json. Set a real secret for this deployment.");

// A reset token is a bearer credential: whoever reads it can set that account's password. Returning it in
// the HTTP response exists so a developer can finish the flow without an email provider, so it is opt-in by
// configuration rather than implied by the environment, and it is refused outright outside Development.
var security = builder.Configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>()
               ?? new SecurityOptions();
if (security.ExposeResetTokenInResponse)
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException(
            "Security:ExposeResetTokenInResponse is enabled outside Development. It puts a password-reset token "
            + "in the response body of POST /auth/forgot-password. Turn it off for this deployment.");

    Console.WriteLine("Security:ExposeResetTokenInResponse is ON: POST /auth/forgot-password returns the reset "
                      + "token in its response body. Development only; never enable this on a public host.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        options.Events = new JwtBearerEvents
        {
            // Browsers cannot send an Authorization header on a WebSocket handshake.
            OnMessageReceived = context =>
            {
                if (context.Request.Path.StartsWithSegments("/hubs"))
                {
                    var token = context.Request.Query["access_token"];
                    if (!string.IsNullOrWhiteSpace(token)) context.Token = token;
                }

                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

// ---- rate limiting --------------------------------------------------------
var rateLimits = builder.Configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
                 ?? new RateLimitingOptions();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (context.Request.Path.StartsWithSegments("/swagger") ||
            context.Request.Path.StartsWithSegments("/healthz"))
            return RateLimitPartition.GetNoLimiter("infrastructure");

        return RateLimitPartition.GetFixedWindowLimiter(PartitionKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimits.GlobalPermitLimitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });

    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        "auth:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimits.AuthPermitLimitPerFiveMinutes,
            Window = TimeSpan.FromMinutes(5),
            QueueLimit = 0
        }));

    options.AddPolicy("write", context => RateLimitPartition.GetFixedWindowLimiter(
        "write:" + PartitionKey(context),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimits.WritePermitLimitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            type = "https://httpstatuses.io/429",
            title = "Too many requests",
            status = 429,
            detail = "The rate limit for this endpoint was exceeded. Retry later.",
            traceId = context.HttpContext.TraceIdentifier
        }, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json", token);
    };
});

// ---- api versioning, swagger, mvc ----------------------------------------
builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.AssumeDefaultVersionWhenUnspecified = true;
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    });

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ERP API",
        Version = "v1",
        Description = "Branches, warehouses, employees, catalogue, stock, orders, payments and approvals. "
                      + "Sign in at POST /api/v1/auth/login, then use the Authorize button with the access token."
    });

    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the access token from POST /api/v1/auth/login.",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    };

    options.AddSecurityDefinition("Bearer", scheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = Array.Empty<string>() });
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: new[] { "ready" });

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseMiddleware<GlobalExceptionHandlingMiddleware>();

// ---- the React UI is served from this same site, so UI and API share one origin ----
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "ERP API v1");
    options.DocumentTitle = "ERP API";
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapHealthChecks("/healthz");
app.MapHealthChecks("/healthz/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

await DbInitializer.InitializeAsync(app.Services);

var hangfireOptions = app.Configuration.GetSection(HangfireOptions.SectionName).Get<HangfireOptions>()
                      ?? new HangfireOptions();

if (hangfireOptions.Enabled)
{
    app.UseHangfireDashboard("/hangfire", new DashboardOptions
    {
        Authorization = new IDashboardAuthorizationFilter[]
        {
            new HangfireDashboardAuthorizationFilter(app.Environment, hangfireOptions)
        },
        DashboardTitle = "ERP background jobs"
    });

    HangfireSetup.RegisterRecurringJobs(app.Logger);
}

// Client-side routes fall back to the SPA shell; API, hub, swagger and health paths keep their 404.
app.MapFallback(async context =>
{
    if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var path = context.Request.Path.Value ?? "/";
    if (path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/hubs", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/healthz", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/hangfire", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var index = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html");
    if (!File.Exists(index))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(index);
});

app.Run();

static string PartitionKey(HttpContext context) =>
    context.User.FindFirstValue(ClaimTypes.NameIdentifier)
    ?? context.Connection.RemoteIpAddress?.ToString()
    ?? "anonymous";

/// <summary>Exposed so the endpoint tests can host the real pipeline.</summary>
public partial class Program { }

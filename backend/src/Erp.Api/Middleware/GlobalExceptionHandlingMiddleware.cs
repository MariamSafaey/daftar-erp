using System.Diagnostics;
using Erp.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Middleware;

/// <summary>Turns every exception into an RFC 7807 problem document. Stack traces never leave the server.</summary>
public class GlobalExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionHandlingMiddleware> _logger;

    public GlobalExceptionHandlingMiddleware(RequestDelegate next, ILogger<GlobalExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception exception)
        {
            await HandleAsync(context, exception);
        }
    }

    private async Task HandleAsync(HttpContext context, Exception exception)
    {
        if (context.Response.HasStarted)
        {
            _logger.LogError(exception, "Response already started; cannot write a problem document.");
            return;
        }

        var (status, title, code, errors) = exception switch
        {
            ValidationAppException validation => (StatusCodes.Status400BadRequest, "Validation failed", "validation_failed", validation.Errors),
            UnauthorizedException => (StatusCodes.Status401Unauthorized, "Authentication failed", "unauthorized", (IDictionary<string, string[]>?)null),
            AccountLockedException locked => (StatusCodes.Status423Locked, "Account locked", "account_locked", null),
            ForbiddenException forbidden => (StatusCodes.Status403Forbidden, "Forbidden", forbidden.Code, null),
            NotFoundException => (StatusCodes.Status404NotFound, "Not found", "not_found", null),
            ConflictException => (StatusCodes.Status409Conflict, "Conflict", "conflict", null),
            DomainException domain => (StatusCodes.Status409Conflict, "Business rule violated", domain.Code, null),
            // A unique index is the last line of defence behind an application-generated value such as an
            // order number. Losing that race is a conflict the caller can act on, not a server fault.
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Conflict", "concurrency_conflict", null),
            DbUpdateException update when IsUniqueViolation(update) =>
                (StatusCodes.Status409Conflict, "Conflict", "duplicate_value", null),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected error", "internal_error", null)
        };

        if (status >= 500)
            _logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
        else
            _logger.LogWarning("Handled {ExceptionType} on {Method} {Path}: {Message}",
                exception.GetType().Name, context.Request.Method, context.Request.Path, exception.Message);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = status >= 500 ? "An unexpected error occurred. Quote the trace id when reporting it." : exception.Message,
            Type = $"https://httpstatuses.io/{status}",
            Instance = context.Request.Path
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;
        if (errors is not null) problem.Extensions["errors"] = errors;

        context.Response.Clear();
        context.Response.StatusCode = status;
        if (exception is AccountLockedException accountLocked)
            context.Response.Headers.RetryAfter = (accountLocked.RetryAfterMinutes * 60).ToString();
        // WriteAsJsonAsync sets its own content type, so it has to be given the problem+json one here
        // or the response would claim application/json.
        await context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null,
            "application/problem+json");
    }

    /// <summary>
    /// True when the failure is a unique index rejecting a duplicate value. SQL Server reports 2601 (unique
    /// index) and 2627 (unique constraint). Other drivers are asked for their own extended code without a
    /// compile-time dependency on them, so the concurrency tests can use SQLite without the API shipping it.
    /// </summary>
    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        var inner = exception.InnerException;
        if (inner is null) return false;

        if (inner is Microsoft.Data.SqlClient.SqlException sql) return sql.Number is 2601 or 2627;

        var extended = inner.GetType().GetProperty("SqliteExtendedErrorCode")?.GetValue(inner);
        return extended is int code && code is 2067 or 1555;
    }
}

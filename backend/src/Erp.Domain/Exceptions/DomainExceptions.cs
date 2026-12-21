namespace Erp.Domain.Exceptions;

/// <summary>A business rule was violated. Maps to HTTP 409 by the API exception middleware.</summary>
public class DomainException : Exception
{
    public string Code { get; }

    public DomainException(string message, string code = "domain_rule_violation") : base(message)
    {
        Code = code;
    }
}

/// <summary>An entity was expected but not found. Maps to HTTP 404.</summary>
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }

    public NotFoundException(string entity, object key)
        : base($"{entity} with id '{key}' was not found.") { }
}

/// <summary>Input failed validation. Maps to HTTP 400 with a field error dictionary.</summary>
public class ValidationAppException : Exception
{
    public IDictionary<string, string[]> Errors { get; }

    public ValidationAppException(string message) : base(message)
    {
        Errors = new Dictionary<string, string[]> { ["request"] = new[] { message } };
    }

    public ValidationAppException(IDictionary<string, string[]> errors)
        : base("One or more validation errors occurred.")
    {
        Errors = errors;
    }
}

/// <summary>The request conflicts with the current state. Maps to HTTP 409.</summary>
public class ConflictException : Exception
{
    public ConflictException(string message) : base(message) { }

    public ConflictException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// The caller is authenticated but not allowed. Maps to HTTP 403.
/// <see cref="Code"/> defaults to "forbidden"; a refusal the interface wants to translate passes its own,
/// so "not your order" and "wrong branch" do not both arrive as the same wall.
/// </summary>
public class ForbiddenException : Exception
{
    public ForbiddenException(string message, string code = "forbidden") : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>Authentication failed. Maps to HTTP 401.</summary>
public class UnauthorizedException : Exception
{
    public UnauthorizedException(string message) : base(message) { }
}

/// <summary>
/// The credentials were right but the account is locked after repeated failures. Maps to HTTP 423, so the
/// interface can say "locked, wait N minutes" instead of pretending the password was wrong.
/// </summary>
public class AccountLockedException : Exception
{
    public AccountLockedException(string message, int retryAfterMinutes) : base(message)
    {
        RetryAfterMinutes = retryAfterMinutes;
    }

    /// <summary>Whole minutes left on the lockout, at least one.</summary>
    public int RetryAfterMinutes { get; }
}

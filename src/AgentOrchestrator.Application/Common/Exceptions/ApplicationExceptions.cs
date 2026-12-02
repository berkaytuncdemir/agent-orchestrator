namespace AgentOrchestrator.Application.Common.Exceptions;

/// <summary>Base class for errors the API layer maps to HTTP problem responses.</summary>
public abstract class OrchestratorApplicationException : Exception
{
    protected OrchestratorApplicationException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>Maps to HTTP 404.</summary>
public sealed class NotFoundException : OrchestratorApplicationException
{
    public NotFoundException(string resource, object key)
        : base($"{resource} '{key}' was not found.")
    {
        Resource = resource;
        Key = key;
    }

    public string Resource { get; }

    public object Key { get; }
}

/// <summary>Maps to HTTP 409: the request is valid but conflicts with the current state.</summary>
public sealed class ConflictException : OrchestratorApplicationException
{
    public ConflictException(string message)
        : base(message)
    {
    }
}

/// <summary>Maps to HTTP 400 with per-field errors.</summary>
public sealed class RequestValidationException : OrchestratorApplicationException
{
    public RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base("One or more validation errors occurred.")
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}

/// <summary>Maps to HTTP 403: the caller is authenticated but may not act on this resource.</summary>
public sealed class ForbiddenException : OrchestratorApplicationException
{
    public ForbiddenException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Maps to HTTP 409: another writer changed the aggregate first (optimistic concurrency token).
/// Raised by the persistence adapter so the application never depends on EF Core types.
/// </summary>
public sealed class ConcurrencyConflictException : OrchestratorApplicationException
{
    public ConcurrencyConflictException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

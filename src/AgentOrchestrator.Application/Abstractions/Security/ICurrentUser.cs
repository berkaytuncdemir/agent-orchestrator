namespace AgentOrchestrator.Application.Abstractions.Security;

/// <summary>
/// The caller of a use case. Implemented by the API from the authenticated principal; outside a
/// request (background worker, start-up recovery) it is anonymous.
/// </summary>
public interface ICurrentUser
{
    /// <summary>Stable subject identifier, or <c>null</c> when nobody is authenticated.</summary>
    string? UserId { get; }

    /// <summary>Administrators may act on every workflow, not only their own.</summary>
    bool IsAdministrator { get; }
}

/// <summary>Default for code that runs outside an HTTP request.</summary>
public sealed class AnonymousCurrentUser : ICurrentUser
{
    public static readonly AnonymousCurrentUser Instance = new();

    public string? UserId => null;

    public bool IsAdministrator => false;
}

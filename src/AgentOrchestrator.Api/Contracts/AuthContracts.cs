namespace AgentOrchestrator.Api.Contracts;

/// <summary>Body of <c>POST /api/auth/demo-token</c>.</summary>
public sealed record DemoTokenRequest
{
    /// <summary><c>Admin</c> or <c>Operator</c> (default).</summary>
    public string? Role { get; init; }

    /// <summary>Optional handle (3-32 lowercase letters, digits or dashes); defaults to the role name.</summary>
    public string? Name { get; init; }
}

/// <summary>The authenticated caller.</summary>
public sealed record CurrentUserResponse(string Id, string Name, string Role, string AuthMethod);

/// <summary>An issued access token.</summary>
public sealed record AuthTokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAtUtc, CurrentUserResponse User);

/// <summary>What the client needs to know before signing in.</summary>
public sealed record AuthConfigResponse(bool DemoTokensEnabled, IReadOnlyList<string> Roles);

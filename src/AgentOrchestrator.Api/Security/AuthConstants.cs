namespace AgentOrchestrator.Api.Security;

/// <summary>The two roles of the system.</summary>
public static class AppRoles
{
    /// <summary>Everything an operator can do, plus provider API keys and steering any workflow.</summary>
    public const string Admin = "Admin";

    /// <summary>Starts, watches and steers their own workflows.</summary>
    public const string Operator = "Operator";

    public static IReadOnlyList<string> All { get; } = new[] { Admin, Operator };

    /// <summary>Returns the canonical spelling of a known role, or <c>null</c>.</summary>
    public static string? Normalize(string? role) =>
        All.FirstOrDefault(r => string.Equals(r, role?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Authorization policy names used by controllers and the SignalR hub.</summary>
public static class AuthPolicies
{
    /// <summary>Any authenticated Operator or Admin.</summary>
    public const string Operator = "operator";

    /// <summary>Admins only.</summary>
    public const string Admin = "admin";
}

/// <summary>Claim types carried by access tokens and API-key principals.</summary>
public static class AppClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";

    /// <summary>How the caller authenticated: <c>jwt</c>, <c>demo</c> or <c>api_key</c>.</summary>
    public const string AuthMethod = "auth_method";
}

/// <summary>Authentication scheme names.</summary>
public static class AuthSchemes
{
    /// <summary>Policy scheme: API key when the header is present, JWT bearer otherwise.</summary>
    public const string Default = "bearer-or-api-key";

    public const string ApiKey = "api-key";

    public const string ApiKeyHeader = "X-Api-Key";

    /// <summary>Browsers cannot set headers on WebSocket requests, so SignalR sends the token in the query.</summary>
    public const string HubAccessTokenQuery = "access_token";
}

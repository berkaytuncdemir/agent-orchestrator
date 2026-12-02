using System.Text;

namespace AgentOrchestrator.Api.Security;

/// <summary>Configuration section <c>Auth</c>.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Signing keys shorter than this are rejected at start-up (HMAC-SHA256 needs 256 bits).</summary>
    public const int MinSigningKeyBytes = 32;

    public JwtOptions Jwt { get; set; } = new();

    public DemoTokenOptions DemoTokens { get; set; } = new();

    /// <summary>Static API keys for machine clients (CI, scripts). Only SHA-256 hashes are configured.</summary>
    public IList<ApiKeyOptions> ApiKeys { get; } = new List<ApiKeyOptions>();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Jwt.Issuer) || string.IsNullOrWhiteSpace(Jwt.Audience))
        {
            errors.Add("Auth:Jwt:Issuer and Auth:Jwt:Audience are required.");
        }

        if (!string.IsNullOrEmpty(Jwt.SigningKey) && Encoding.UTF8.GetByteCount(Jwt.SigningKey) < MinSigningKeyBytes)
        {
            errors.Add($"Auth:Jwt:SigningKey must be at least {MinSigningKeyBytes} bytes.");
        }

        if (Jwt.TokenLifetime <= TimeSpan.Zero || Jwt.TokenLifetime > TimeSpan.FromDays(7))
        {
            errors.Add("Auth:Jwt:TokenLifetime must be positive and at most 7 days.");
        }

        for (var i = 0; i < ApiKeys.Count; i++)
        {
            var key = ApiKeys[i];
            if (string.IsNullOrWhiteSpace(key.Name))
            {
                errors.Add($"Auth:ApiKeys:{i}:Name is required.");
            }

            if (AppRoles.Normalize(key.Role) is null)
            {
                errors.Add($"Auth:ApiKeys:{i}:Role must be one of {string.Join(", ", AppRoles.All)}.");
            }

            if (key.KeySha256.Length != 64 || !key.KeySha256.All(Uri.IsHexDigit))
            {
                errors.Add($"Auth:ApiKeys:{i}:KeySha256 must be a 64-character hex SHA-256 digest.");
            }
        }

        return errors;
    }
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "agent-orchestrator";

    public string Audience { get; set; } = "agent-orchestrator";

    /// <summary>
    /// HMAC signing secret (at least 32 bytes). When empty, a random key is generated once and
    /// persisted to <see cref="KeyFile"/> so tokens survive restarts.
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Where the generated key is stored; relative paths resolve against the working directory.</summary>
    public string KeyFile { get; set; } = "data/jwt-signing.key";

    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(8);
}

public sealed class DemoTokenOptions
{
    /// <summary>
    /// Enables <c>POST /api/auth/demo-token</c>, which issues a token for any role without a
    /// password. Meant for local development and demos only; keep it off in production.
    /// </summary>
    public bool Enabled { get; set; }
}

public sealed class ApiKeyOptions
{
    public string Name { get; set; } = string.Empty;

    public string Role { get; set; } = AppRoles.Operator;

    /// <summary>Lower- or upper-case hex SHA-256 of the key. The key itself is never stored.</summary>
    public string KeySha256 { get; set; } = string.Empty;
}

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AgentOrchestrator.Api.Security;

/// <summary>A signed access token and its expiry.</summary>
public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Issues HS256-signed JWT access tokens for the orchestrator's own audience.</summary>
public interface IAccessTokenIssuer
{
    AccessToken Issue(string userId, string displayName, string role, string authMethod);
}

public sealed class AccessTokenIssuer : IAccessTokenIssuer
{
    private readonly JwtSigningKeyProvider _keys;
    private readonly JwtOptions _options;
    private readonly TimeProvider _time;
    private readonly JsonWebTokenHandler _handler = new();

    public AccessTokenIssuer(JwtSigningKeyProvider keys, IOptions<AuthOptions> options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        _keys = keys;
        _options = options.Value.Jwt;
        _time = time;
    }

    public AccessToken Issue(string userId, string displayName, string role, string authMethod)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        var canonicalRole = AppRoles.Normalize(role) ?? throw new ArgumentException($"Unknown role '{role}'.", nameof(role));

        var now = _time.GetUtcNow();
        var expires = now.Add(_options.TokenLifetime);
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_keys.Key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [AppClaims.Subject] = userId,
                [AppClaims.Name] = displayName,
                [AppClaims.Role] = canonicalRole,
                [AppClaims.AuthMethod] = authMethod,
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            },
        });

        return new AccessToken(token, expires);
    }
}

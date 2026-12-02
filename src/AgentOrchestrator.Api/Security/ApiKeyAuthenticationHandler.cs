using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Api.Security;

/// <summary>
/// Authenticates machine clients by the <c>X-Api-Key</c> header. Configured keys are stored only
/// as SHA-256 digests and compared in constant time.
/// </summary>
public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IOptionsMonitor<AuthOptions> _auth;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IOptionsMonitor<AuthOptions> auth)
        : base(options, logger, encoder)
    {
        _auth = auth;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(AuthSchemes.ApiKeyHeader, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var presented = SHA256.HashData(Encoding.UTF8.GetBytes(values.ToString().Trim()));
        ApiKeyOptions? match = null;
        foreach (var candidate in _auth.CurrentValue.ApiKeys)
        {
            // Compare against every key without short-circuiting so timing reveals nothing.
            if (CryptographicOperations.FixedTimeEquals(presented, Convert.FromHexString(candidate.KeySha256)))
            {
                match ??= candidate;
            }
        }

        if (match is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));
        }

        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(AppClaims.Subject, $"apikey:{match.Name}"),
                new Claim(AppClaims.Name, match.Name),
                new Claim(AppClaims.Role, AppRoles.Normalize(match.Role) ?? AppRoles.Operator),
                new Claim(AppClaims.AuthMethod, "api_key"),
            },
            Scheme.Name,
            AppClaims.Name,
            AppClaims.Role);

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

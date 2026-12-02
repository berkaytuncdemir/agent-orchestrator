using System.Security.Claims;
using System.Text.RegularExpressions;
using AgentOrchestrator.Api.Contracts;
using AgentOrchestrator.Api.RateLimiting;
using AgentOrchestrator.Api.Security;
using AgentOrchestrator.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Api.Controllers;

/// <summary>Sign-in helpers: auth configuration, demo tokens and the current caller.</summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed partial class AuthController : ControllerBase
{
    private readonly IAccessTokenIssuer _tokens;
    private readonly IOptionsMonitor<AuthOptions> _options;
    private readonly ILogger<AuthController> _logger;

    public AuthController(IAccessTokenIssuer tokens, IOptionsMonitor<AuthOptions> options, ILogger<AuthController> logger)
    {
        _tokens = tokens;
        _options = options;
        _logger = logger;
    }

    /// <summary>Whether one-click demo sessions are available and which roles exist.</summary>
    [HttpGet("config")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthConfigResponse>(StatusCodes.Status200OK)]
    public AuthConfigResponse Config() => new(_options.CurrentValue.DemoTokens.Enabled, AppRoles.All);

    /// <summary>
    /// Issues a demo access token for the requested role without credentials. Available only when
    /// <c>Auth:DemoTokens:Enabled</c> is true (development and demos); 404 otherwise.
    /// </summary>
    [HttpPost("demo-token")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public AuthTokenResponse DemoToken([FromBody] DemoTokenRequest? request)
    {
        if (!_options.CurrentValue.DemoTokens.Enabled)
        {
            throw new NotFoundException("Endpoint", "demo-token");
        }

        var errors = new Dictionary<string, string[]>();
        var role = request?.Role is null ? AppRoles.Operator : AppRoles.Normalize(request.Role);
        if (role is null)
        {
            errors[nameof(DemoTokenRequest.Role)] = new[] { $"Role must be one of {string.Join(", ", AppRoles.All)}." };
        }

        var name = string.IsNullOrWhiteSpace(request?.Name) ? (role ?? AppRoles.Operator).ToLowerInvariant() : request.Name.Trim();
        if (!HandlePattern().IsMatch(name))
        {
            errors[nameof(DemoTokenRequest.Name)] = new[] { "Name must be 3-32 lowercase letters, digits or dashes." };
        }

        if (errors.Count > 0 || role is null)
        {
            throw new RequestValidationException(errors);
        }

        var userId = $"demo:{name}";
        var token = _tokens.Issue(userId, name, role, "demo");
        _logger.LogInformation("Issued a demo token for {UserId} ({Role})", userId, role);
        return new AuthTokenResponse(token.Token, "Bearer", token.ExpiresAt, new CurrentUserResponse(userId, name, role, "demo"));
    }

    /// <summary>The authenticated caller as the API sees it.</summary>
    [HttpGet("me")]
    [Authorize(Policy = AuthPolicies.Operator)]
    [EnableRateLimiting(RateLimitPolicies.Api)]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public CurrentUserResponse Me() => new(
        Claim(User, AppClaims.Subject),
        Claim(User, AppClaims.Name),
        Claim(User, AppClaims.Role),
        Claim(User, AppClaims.AuthMethod));

    private static string Claim(ClaimsPrincipal user, string type) => user.FindFirst(type)?.Value ?? string.Empty;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{2,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex HandlePattern();
}

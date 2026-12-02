using System.Globalization;
using System.Threading.RateLimiting;
using AgentOrchestrator.Api.RateLimiting;
using AgentOrchestrator.Application.Abstractions.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AgentOrchestrator.Api.Security;

public static class SecurityServiceCollectionExtensions
{
    /// <summary>JWT bearer + API key authentication, role-based authorization and rate limiting.</summary>
    public static IServiceCollection AddApiSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>());
        services.Configure<RateLimitingOptions>(configuration.GetSection(RateLimitingOptions.SectionName));

        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<JwtSigningKeyProvider>();
        services.AddSingleton<IAccessTokenIssuer, AccessTokenIssuer>();
        services.Replace(ServiceDescriptor.Scoped<ICurrentUser, HttpContextCurrentUser>());

        services.AddAuthentication(AuthSchemes.Default)
            .AddPolicyScheme(AuthSchemes.Default, "Bearer token or API key", o =>
                o.ForwardDefaultSelector = context => context.Request.Headers.ContainsKey(AuthSchemes.ApiKeyHeader)
                    ? AuthSchemes.ApiKey
                    : JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(AuthSchemes.ApiKey, null);

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<JwtSigningKeyProvider, IOptions<AuthOptions>>((bearer, keys, auth) =>
            {
                var jwt = auth.Value.Jwt;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = keys.Key,
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    NameClaimType = AppClaims.Name,
                    RoleClaimType = AppClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
                bearer.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        // WebSocket and SSE requests cannot carry an Authorization header from a browser.
                        var token = context.Request.Query[AuthSchemes.HubAccessTokenQuery];
                        if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase))
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.Operator, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.Operator, AppRoles.Admin))
            .AddPolicy(AuthPolicies.Admin, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.Admin))
            // Secure by default: an endpoint without its own metadata still needs a signed-in caller.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(RateLimitPolicies.Api, context => FixedWindow(context, l => l.ApiPermitsPerMinute));
            o.AddPolicy(RateLimitPolicies.Auth, context => FixedWindow(context, l => l.AuthPermitsPerMinute, byIpOnly: true));
            o.AddPolicy(RateLimitPolicies.WorkflowCreate, context =>
            {
                var limits = Limits(context);
                return limits.Enabled
                    ? RateLimitPartition.GetSlidingWindowLimiter(PartitionKey(context, byIpOnly: false), _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limits.WorkflowCreatesPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = SlidingWindowSegments,
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter(PartitionKey(context, byIpOnly: false));
            });
            o.OnRejected = WriteRejectionAsync;
        });

        return services;
    }

    /// <summary>
    /// Trusts <c>X-Forwarded-For/Proto</c> from one reverse proxy hop (nginx in Docker) so rate
    /// limits see the real client IP. Enable only when the API is reachable through the proxy alone.
    /// </summary>
    public static IApplicationBuilder UseTrustedForwardedHeaders(this IApplicationBuilder app, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!configuration.GetValue<bool>("ReverseProxy:TrustForwardedHeaders"))
        {
            return app;
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
        };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        return app.UseForwardedHeaders(options);
    }

    private const int SlidingWindowSegments = 6;

    private static readonly TimeSpan SlidingWindowSegment = TimeSpan.FromMinutes(1) / SlidingWindowSegments;

    private static RateLimitingOptions Limits(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;

    private static RateLimitPartition<string> FixedWindow(HttpContext context, Func<RateLimitingOptions, int> permits, bool byIpOnly = false)
    {
        var limits = Limits(context);
        var key = PartitionKey(context, byIpOnly);
        return limits.Enabled
            ? RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, permits(limits)),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            })
            : RateLimitPartition.GetNoLimiter(key);
    }

    private static string PartitionKey(HttpContext context, bool byIpOnly)
    {
        var subject = context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst(AppClaims.Subject)?.Value : null;
        return !byIpOnly && subject is not null
            ? $"user:{subject}"
            : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
    }

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        // Fixed windows report the exact wait; sliding windows free capacity one segment at a time.
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var exact) ? exact : SlidingWindowSegment;
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        var detail = $"Too many requests. Retry after {seconds} s.";

        http.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("AgentOrchestrator.Api.RateLimiting")
            .LogWarning("Rate limit exceeded for {Method} {Path}", http.Request.Method, http.Request.Path);

        await http.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Rate limit exceeded",
                Detail = detail,
                Type = "https://httpstatuses.io/429",
            },
        }).ConfigureAwait(false);
    }

    private sealed class AuthOptionsValidator : IValidateOptions<AuthOptions>
    {
        public ValidateOptionsResult Validate(string? name, AuthOptions options)
        {
            var errors = options.Validate();
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
    }
}

using AgentOrchestrator.Application.Abstractions.Security;

namespace AgentOrchestrator.Api.Security;

/// <summary>The authenticated caller of the current HTTP request (anonymous outside a request).</summary>
public sealed class HttpContextCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;

    public HttpContextCurrentUser(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    public string? UserId
    {
        get
        {
            var user = _accessor.HttpContext?.User;
            return user?.Identity?.IsAuthenticated == true ? user.FindFirst(AppClaims.Subject)?.Value : null;
        }
    }

    public bool IsAdministrator => _accessor.HttpContext?.User.IsInRole(AppRoles.Admin) == true;
}

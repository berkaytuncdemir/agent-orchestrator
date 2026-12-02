using AgentOrchestrator.Api.Extensions;
using AgentOrchestrator.Api.Hubs;
using AgentOrchestrator.Api.Security;
using AgentOrchestrator.Application;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<OrchestratorOptions>(builder.Configuration.GetSection(OrchestratorOptions.SectionName));
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi(builder.Configuration);
builder.Services.AddApiSecurity(builder.Configuration);

var app = builder.Build();

app.UseTrustedForwardedHeaders(app.Configuration);
app.UseExceptionHandler();
// Empty 401/403/404 responses become RFC 9457 problem details.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Orchestrator API v1"));
}

app.UseRouting();
app.UseCors(ApiServiceCollectionExtensions.FrontendCorsPolicy);
app.UseAuthentication();
app.UseAuthorization();
// After authentication so limits are partitioned per user, not only per IP.
app.UseRateLimiter();

app.MapControllers();
app.MapHub<WorkflowHub>(WorkflowHub.Route);
app.MapHealthChecks("/health").AllowAnonymous();
app.MapGet("/", () => Results.Redirect(app.Environment.IsDevelopment() ? "/swagger" : "/health")).ExcludeFromDescription().AllowAnonymous();

app.Run();

/// <summary>Entry point; public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program
{
    protected Program()
    {
    }
}

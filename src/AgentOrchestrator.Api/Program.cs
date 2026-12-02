using AgentOrchestrator.Api.Extensions;
using AgentOrchestrator.Api.Hubs;
using AgentOrchestrator.Application;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<OrchestratorOptions>(builder.Configuration.GetSection(OrchestratorOptions.SectionName));
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Orchestrator API v1"));
}

app.UseCors(ApiServiceCollectionExtensions.FrontendCorsPolicy);

app.MapControllers();
app.MapHub<WorkflowHub>(WorkflowHub.Route);
app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Redirect(app.Environment.IsDevelopment() ? "/swagger" : "/health")).ExcludeFromDescription();

app.Run();

/// <summary>Entry point; public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program
{
    protected Program()
    {
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using AgentOrchestrator.Api.ErrorHandling;
using AgentOrchestrator.Api.Hubs;
using AgentOrchestrator.Application.Abstractions.Messaging;

namespace AgentOrchestrator.Api.Extensions;

public static class ApiServiceCollectionExtensions
{
    public const string FrontendCorsPolicy = "frontend";

    /// <summary>Applies the API's JSON conventions (camelCase, enums as strings) to an options instance.</summary>
    public static void ConfigureJson(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        if (!options.Converters.OfType<JsonStringEnumConverter>().Any())
        {
            options.Converters.Add(new JsonStringEnumConverter());
        }
    }

    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddControllers().AddJsonOptions(o => ConfigureJson(o.JsonSerializerOptions));
        services.AddSignalR().AddJsonProtocol(o => ConfigureJson(o.PayloadSerializerOptions));
        services.AddSingleton<IWorkflowEventPublisher, SignalRWorkflowEventPublisher>();

        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
        {
            ctx.ProblemDetails.Instance ??= $"{ctx.HttpContext.Request.Method} {ctx.HttpContext.Request.Path}";
            ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier;
        });
        services.AddExceptionHandler<GlobalExceptionHandler>();

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() is { Length: > 0 } configured
            ? configured
            : new[] { "http://localhost:5173", "http://127.0.0.1:5173" };

        services.AddCors(o => o.AddPolicy(FrontendCorsPolicy, policy => policy
            .WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders("Location")));

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(o =>
        {
            o.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
            {
                Title = "Multi-Agent Workflow Orchestrator API",
                Version = "v1",
                Description = "REST API for creating and steering multi-agent workflows. Real-time events stream over SignalR at /hubs/workflows.",
            });
        });

        return services;
    }
}

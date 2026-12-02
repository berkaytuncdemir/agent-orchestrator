using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Infrastructure.Llm;
using AgentOrchestrator.Infrastructure.Llm.Mock;
using AgentOrchestrator.Infrastructure.Persistence;
using AgentOrchestrator.Infrastructure.Queue;
using AgentOrchestrator.Infrastructure.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Orchestrator";
    public const string DefaultConnectionString = "Data Source=data/orchestrator.db";

    /// <summary>
    /// Registers persistence, LLM providers, the work queue and the background worker. Hosted
    /// services start in registration order, so the database is migrated before the worker runs.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<QueueOptions>(configuration.GetSection(QueueOptions.SectionName));
        services.Configure<WorkerOptions>(configuration.GetSection(WorkerOptions.SectionName));
        services.Configure<LlmOptions>(configuration.GetSection(LlmOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);

        // Persistence. The connection string is resolved from the final IConfiguration when the
        // context is built, so configuration sources added after registration (tests, hosting
        // overrides) are honoured.
        services.AddSingleton<SqlitePragmaInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName) ?? DefaultConnectionString;
            var database = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            options.UseSqlite(connectionString, sqlite => sqlite
                .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                .ExecutionStrategy(dependencies => new SqliteRetryingExecutionStrategy(dependencies, database.MaxRetryCount, database.MaxRetryDelay)));
            options.AddInterceptors(sp.GetRequiredService<SqlitePragmaInterceptor>());
        });
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IWorkflowRunRepository, WorkflowRunRepository>();
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

        // LLM providers
        services.AddSingleton<ILlmCredentialStore, InMemoryLlmCredentialStore>();
        services.AddSingleton<MockLlmProvider>();
        services.AddHttpClient<OpenAiProvider>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<LlmOptions>>().Value.OpenAI;
            client.BaseAddress = options.BaseUrl;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        services.AddHttpClient<AnthropicProvider>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<LlmOptions>>().Value.Anthropic;
            client.BaseAddress = options.BaseUrl;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        services.AddTransient<ILlmProvider>(sp => sp.GetRequiredService<MockLlmProvider>());
        services.AddTransient<ILlmProvider>(sp => sp.GetRequiredService<OpenAiProvider>());
        services.AddTransient<ILlmProvider>(sp => sp.GetRequiredService<AnthropicProvider>());
        services.AddScoped<ILlmProviderResolver, LlmProviderResolver>();

        // Queue and background processing
        services.AddSingleton<IWorkflowQueue, ChannelWorkflowQueue>();
        services.AddHostedService<DatabaseInitializer>();
        services.AddHostedService<WorkflowWorker>();

        return services;
    }
}

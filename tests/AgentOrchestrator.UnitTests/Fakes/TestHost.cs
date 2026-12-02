using AgentOrchestrator.Application;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentOrchestrator.UnitTests.Fakes;

/// <summary>Builds the real application DI graph with in-memory ports.</summary>
public sealed class TestHost : IDisposable
{
    public TestHost(Action<OrchestratorOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication(o =>
        {
            o.HumanApprovalTimeout = TimeSpan.FromSeconds(10);
            configure?.Invoke(o);
        });

        services.AddSingleton(Store);
        services.AddSingleton<IWorkflowRunRepository>(Store);
        services.AddSingleton<IUnitOfWork>(Store);
        services.AddSingleton<IWorkflowEventPublisher>(Publisher);
        services.AddSingleton<IWorkflowQueue>(Queue);
        services.AddSingleton<ILlmProviderResolver>(Llm);

        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public InMemoryWorkflowStore Store { get; } = new();

    public RecordingEventPublisher Publisher { get; } = new();

    public InMemoryWorkflowQueue Queue { get; } = new();

    public ScriptedLlmProvider Llm { get; } = new();

    public ServiceProvider Services { get; }

    public T Get<T>()
        where T : notnull =>
        Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    public void Dispose() => Services.Dispose();
}

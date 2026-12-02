using AgentOrchestrator.Application.Abstractions.Security;
using AgentOrchestrator.Application.Agents;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.Orchestration;
using AgentOrchestrator.Application.Pricing;
using AgentOrchestrator.Application.Realtime;
using AgentOrchestrator.Application.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the application layer. The host must also register the ports implemented by
    /// Infrastructure/API: <c>IWorkflowRunRepository</c>, <c>IUnitOfWork</c>, <c>IWorkflowQueue</c>,
    /// <c>IWorkflowEventPublisher</c> and <c>ILlmProviderResolver</c>.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services, Action<OrchestratorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var optionsBuilder = services.AddOptions<OrchestratorOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OrchestratorOptions>, OrchestratorOptionsValidator>());
        optionsBuilder.ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);

        // Process-wide coordination state.
        services.TryAddSingleton<IHumanApprovalGate, HumanApprovalGate>();
        services.TryAddSingleton<IWorkflowExecutionRegistry, WorkflowExecutionRegistry>();
        services.TryAddSingleton<IModelPricingCatalog, ModelPricingCatalog>();

        // Agents are stateless; they live per scope alongside the engine that uses them.
        services.TryAddScoped<StructuredLlmInvoker>();
        services.TryAddScoped<IOrchestratorAgent, OrchestratorAgent>();
        services.TryAddScoped<ICriticAgent, CriticAgent>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISpecialistAgent, ResearcherAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISpecialistAgent, ArchitectAgent>());
        services.TryAddScoped<ISpecialistAgentRegistry, SpecialistAgentRegistry>();

        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<IWorkflowEngine, WorkflowEngine>();
        services.TryAddScoped<IWorkflowService, WorkflowService>();

        // Hosts that authenticate callers (the API) replace this with their own implementation.
        services.TryAddSingleton<ICurrentUser>(AnonymousCurrentUser.Instance);

        return services;
    }

    private sealed class OrchestratorOptionsValidator : IValidateOptions<OrchestratorOptions>
    {
        public ValidateOptionsResult Validate(string? name, OrchestratorOptions options)
        {
            var errors = options.Validate();
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
    }
}

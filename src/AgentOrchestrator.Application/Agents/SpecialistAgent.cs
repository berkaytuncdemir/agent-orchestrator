using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application.Agents;

/// <summary>Shared implementation for specialists; each subclass only fixes its role (and therefore its prompt).</summary>
public abstract class SpecialistAgent : ISpecialistAgent
{
    private readonly StructuredLlmInvoker _invoker;
    private readonly OrchestratorOptions _options;

    protected SpecialistAgent(StructuredLlmInvoker invoker, IOptions<OrchestratorOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _invoker = invoker;
        _options = options.Value;
    }

    public abstract AgentRole Role { get; }

    public Task<AgentResult<AgentWorkOutput>> ExecuteAsync(SpecialistTaskContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Role != Role)
        {
            throw new InvalidOperationException($"{GetType().Name} cannot execute a task for role {context.Role}.");
        }

        var invocation = new AgentInvocation(
            context.Runtime,
            PromptLibrary.Specialist(Role),
            PromptLibrary.SpecialistUserPrompt(context, _options.MaxContextCharactersPerDependency),
            new LlmRequestContext(context.WorkflowRunId, context.StepId, Role, LlmPurpose.Execute, context.Goal, context.TaskTitle, context.Iteration, 1));

        return _invoker.InvokeAsync<AgentWorkOutput>(invocation, cancellationToken);
    }
}

public sealed class ResearcherAgent : SpecialistAgent
{
    public ResearcherAgent(StructuredLlmInvoker invoker, IOptions<OrchestratorOptions> options)
        : base(invoker, options)
    {
    }

    public override AgentRole Role => AgentRole.Researcher;
}

public sealed class ArchitectAgent : SpecialistAgent
{
    public ArchitectAgent(StructuredLlmInvoker invoker, IOptions<OrchestratorOptions> options)
        : base(invoker, options)
    {
    }

    public override AgentRole Role => AgentRole.Architect;
}

public sealed class SpecialistAgentRegistry : ISpecialistAgentRegistry
{
    private readonly Dictionary<AgentRole, ISpecialistAgent> _agents;

    public SpecialistAgentRegistry(IEnumerable<ISpecialistAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);
        _agents = agents.ToDictionary(a => a.Role);
    }

    public ISpecialistAgent Get(AgentRole role) =>
        _agents.TryGetValue(role, out var agent)
            ? agent
            : throw new InvalidOperationException($"No specialist agent is registered for role {role}.");
}

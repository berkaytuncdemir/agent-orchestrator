using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Agents;

/// <summary>Plans the work and writes the final report.</summary>
public interface IOrchestratorAgent
{
    Task<AgentResult<ExecutionPlanOutput>> PlanAsync(PlanningContext context, CancellationToken cancellationToken);

    Task<AgentResult<FinalReportOutput>> SynthesizeAsync(SynthesisContext context, CancellationToken cancellationToken);
}

/// <summary>Executes plan tasks for one role (Researcher or Architect).</summary>
public interface ISpecialistAgent
{
    AgentRole Role { get; }

    Task<AgentResult<AgentWorkOutput>> ExecuteAsync(SpecialistTaskContext context, CancellationToken cancellationToken);
}

/// <summary>Reviews specialist output and decides whether it needs another iteration.</summary>
public interface ICriticAgent
{
    Task<AgentResult<ReviewOutput>> ReviewAsync(ReviewContext context, CancellationToken cancellationToken);
}

/// <summary>Resolves the specialist responsible for a role.</summary>
public interface ISpecialistAgentRegistry
{
    ISpecialistAgent Get(AgentRole role);
}

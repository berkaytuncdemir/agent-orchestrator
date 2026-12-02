using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Agents;

/// <summary>Which provider and model an agent call should use.</summary>
public sealed record AgentRuntime(LlmProviderKind Provider, string Model);

/// <summary>The output of an upstream task handed to a downstream agent.</summary>
public sealed record DependencyOutput(AgentRole Role, string Title, string Output);

public sealed record PlanningContext(Guid WorkflowRunId, Guid StepId, string Goal, AgentRuntime Runtime);

public sealed record SpecialistTaskContext(
    Guid WorkflowRunId,
    Guid StepId,
    AgentRole Role,
    string Goal,
    string TaskTitle,
    string Instruction,
    IReadOnlyList<DependencyOutput> Dependencies,
    string? PreviousOutput,
    string? Feedback,
    FeedbackSource FeedbackSource,
    int Iteration,
    AgentRuntime Runtime);

public enum FeedbackSource
{
    None = 0,
    Critic = 1,
    Human = 2,
}

public sealed record ReviewContext(
    Guid WorkflowRunId,
    Guid ReviewStepId,
    string Goal,
    AgentRole AuthorRole,
    string TaskTitle,
    string Instruction,
    string Output,
    int Iteration,
    int MaxIterations,
    int MinAcceptScore,
    AgentRuntime Runtime);

public sealed record SynthesisContext(
    Guid WorkflowRunId,
    Guid StepId,
    string Goal,
    IReadOnlyList<DependencyOutput> TaskOutputs,
    AgentRuntime Runtime);

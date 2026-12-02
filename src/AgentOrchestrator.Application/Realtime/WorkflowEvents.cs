using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Realtime;

/// <summary>
/// Real-time event streamed to clients (SignalR). Every event carries a <see cref="Type"/>
/// discriminator (serialised as <c>type</c>) so the frontend can switch on it regardless of the
/// serializer's polymorphism settings.
/// </summary>
public abstract record WorkflowEvent(string Type, Guid WorkflowRunId, DateTime OccurredAtUtc);

public static class WorkflowEventTypes
{
    public const string WorkflowCreated = "workflow.created";
    public const string WorkflowStatusChanged = "workflow.status_changed";
    public const string StepCreated = "step.created";
    public const string StepStatusChanged = "step.status_changed";
    public const string MessageRecorded = "message.recorded";
    public const string TokenUsage = "telemetry.token_usage";
    public const string ApprovalRequested = "approval.requested";
    public const string ApprovalResolved = "approval.resolved";
    public const string CircuitBreakerTripped = "circuit_breaker.tripped";
}

public sealed record WorkflowCreatedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    string Goal,
    LlmProviderKind Provider,
    string Model) : WorkflowEvent(WorkflowEventTypes.WorkflowCreated, WorkflowRunId, OccurredAtUtc);

public sealed record WorkflowStatusChangedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    WorkflowStatus From,
    WorkflowStatus To,
    string? Reason) : WorkflowEvent(WorkflowEventTypes.WorkflowStatusChanged, WorkflowRunId, OccurredAtUtc);

public sealed record StepCreatedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    Guid StepId,
    int Sequence,
    AgentStepKind Kind,
    AgentRole Role,
    string Title,
    string? TaskKey,
    Guid? ParentStepId,
    int Iteration,
    IReadOnlyList<Guid> DependsOn,
    bool RequiresHumanApproval) : WorkflowEvent(WorkflowEventTypes.StepCreated, WorkflowRunId, OccurredAtUtc);

public sealed record StepStatusChangedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    Guid StepId,
    AgentRole Role,
    AgentStepStatus From,
    AgentStepStatus To,
    int RevisionCount) : WorkflowEvent(WorkflowEventTypes.StepStatusChanged, WorkflowRunId, OccurredAtUtc);

public sealed record MessageRecordedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    AgentMessageDto Message) : WorkflowEvent(WorkflowEventTypes.MessageRecorded, WorkflowRunId, OccurredAtUtc);

public sealed record TokenUsageEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    Guid StepId,
    AgentRole Role,
    string Model,
    TokenUsageDto Usage,
    long LatencyMs,
    TokenUsageDto RunTotal) : WorkflowEvent(WorkflowEventTypes.TokenUsage, WorkflowRunId, OccurredAtUtc);

public sealed record ApprovalRequestedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    Guid StepId,
    AgentRole Role,
    string Title,
    string? Output,
    bool CircuitBreakerTripped) : WorkflowEvent(WorkflowEventTypes.ApprovalRequested, WorkflowRunId, OccurredAtUtc);

public sealed record ApprovalResolvedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    Guid StepId,
    HumanDecision Decision,
    string? Feedback) : WorkflowEvent(WorkflowEventTypes.ApprovalResolved, WorkflowRunId, OccurredAtUtc);

public sealed record CircuitBreakerTrippedEvent(
    Guid WorkflowRunId,
    DateTime OccurredAtUtc,
    Guid StepId,
    AgentRole Role,
    int RevisionCount,
    int MaxRevisions,
    CircuitBreakerAction Action) : WorkflowEvent(WorkflowEventTypes.CircuitBreakerTripped, WorkflowRunId, OccurredAtUtc);

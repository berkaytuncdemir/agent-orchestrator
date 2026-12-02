using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Domain.Events;

public sealed record WorkflowCreatedDomainEvent(
    Guid WorkflowRunId,
    string Goal,
    LlmProviderKind Provider,
    string Model,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record WorkflowStatusChangedDomainEvent(
    Guid WorkflowRunId,
    WorkflowStatus From,
    WorkflowStatus To,
    string? Reason,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record AgentStepCreatedDomainEvent(
    Guid WorkflowRunId,
    Guid StepId,
    int Sequence,
    AgentStepKind Kind,
    AgentRole Role,
    string Title,
    string? TaskKey,
    Guid? ParentStepId,
    int Iteration,
    IReadOnlyList<Guid> DependsOn,
    bool RequiresHumanApproval,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record AgentStepStatusChangedDomainEvent(
    Guid WorkflowRunId,
    Guid StepId,
    AgentRole Role,
    AgentStepStatus From,
    AgentStepStatus To,
    int RevisionCount,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record AgentMessageRecordedDomainEvent(
    Guid WorkflowRunId,
    Guid MessageId,
    long Sequence,
    Guid? StepId,
    AgentRole From,
    AgentRole? To,
    MessageType Type,
    string Content,
    string? PayloadJson,
    TokenUsage Usage,
    long? LatencyMs,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record TokenUsageRecordedDomainEvent(
    Guid WorkflowRunId,
    Guid StepId,
    AgentRole Role,
    string Model,
    TokenUsage Usage,
    long LatencyMs,
    TokenUsage RunTotal,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record HumanApprovalRequestedDomainEvent(
    Guid WorkflowRunId,
    Guid StepId,
    AgentRole Role,
    string Title,
    string? Output,
    bool CircuitBreakerTripped,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record HumanApprovalResolvedDomainEvent(
    Guid WorkflowRunId,
    Guid StepId,
    HumanDecision Decision,
    string? Feedback,
    DateTime OccurredAtUtc) : IDomainEvent;

public sealed record CircuitBreakerTrippedDomainEvent(
    Guid WorkflowRunId,
    Guid StepId,
    AgentRole Role,
    int RevisionCount,
    int MaxRevisions,
    CircuitBreakerAction Action,
    DateTime OccurredAtUtc) : IDomainEvent;

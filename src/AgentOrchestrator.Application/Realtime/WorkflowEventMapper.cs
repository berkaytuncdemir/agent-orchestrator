using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Events;

namespace AgentOrchestrator.Application.Realtime;

/// <summary>Translates domain events into the public real-time contract.</summary>
public static class WorkflowEventMapper
{
    public static WorkflowEvent Map(IDomainEvent domainEvent) => domainEvent switch
    {
        WorkflowCreatedDomainEvent e => new WorkflowCreatedEvent(e.WorkflowRunId, e.OccurredAtUtc, e.Goal, e.Provider, e.Model),
        WorkflowStatusChangedDomainEvent e => new WorkflowStatusChangedEvent(e.WorkflowRunId, e.OccurredAtUtc, e.From, e.To, e.Reason),
        AgentStepCreatedDomainEvent e => new StepCreatedEvent(
            e.WorkflowRunId, e.OccurredAtUtc, e.StepId, e.Sequence, e.Kind, e.Role, e.Title, e.TaskKey,
            e.ParentStepId, e.Iteration, e.DependsOn, e.RequiresHumanApproval),
        AgentStepStatusChangedDomainEvent e => new StepStatusChangedEvent(
            e.WorkflowRunId, e.OccurredAtUtc, e.StepId, e.Role, e.From, e.To, e.RevisionCount),
        AgentMessageRecordedDomainEvent e => new MessageRecordedEvent(
            e.WorkflowRunId,
            e.OccurredAtUtc,
            new AgentMessageDto(
                e.MessageId, e.WorkflowRunId, e.Sequence, e.StepId, e.From, e.To, e.Type, e.Content,
                e.PayloadJson, TokenUsageDto.From(e.Usage), e.LatencyMs, e.OccurredAtUtc)),
        TokenUsageRecordedDomainEvent e => new TokenUsageEvent(
            e.WorkflowRunId, e.OccurredAtUtc, e.StepId, e.Role, e.Model, TokenUsageDto.From(e.Usage), e.LatencyMs, TokenUsageDto.From(e.RunTotal)),
        HumanApprovalRequestedDomainEvent e => new ApprovalRequestedEvent(
            e.WorkflowRunId, e.OccurredAtUtc, e.StepId, e.Role, e.Title, e.Output, e.CircuitBreakerTripped),
        HumanApprovalResolvedDomainEvent e => new ApprovalResolvedEvent(e.WorkflowRunId, e.OccurredAtUtc, e.StepId, e.Decision, e.Feedback),
        CircuitBreakerTrippedDomainEvent e => new CircuitBreakerTrippedEvent(
            e.WorkflowRunId, e.OccurredAtUtc, e.StepId, e.Role, e.RevisionCount, e.MaxRevisions, e.Action),
        _ => throw new NotSupportedException($"No real-time mapping for domain event {domainEvent.GetType().Name}."),
    };
}

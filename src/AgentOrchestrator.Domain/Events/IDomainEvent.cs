namespace AgentOrchestrator.Domain.Events;

/// <summary>Something meaningful that happened inside a workflow aggregate.</summary>
public interface IDomainEvent
{
    Guid WorkflowRunId { get; }

    DateTime OccurredAtUtc { get; }
}

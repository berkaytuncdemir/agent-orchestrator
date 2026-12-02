namespace AgentOrchestrator.Domain.Exceptions;

/// <summary>
/// Raised when a revision is requested for a step whose circuit breaker is open
/// (the configured maximum number of critic revisions has been reached).
/// </summary>
public sealed class RevisionLimitExceededException : DomainException
{
    public RevisionLimitExceededException(Guid stepId, int maxRevisions)
        : base($"Step '{stepId}' reached the maximum of {maxRevisions} revision(s); the circuit breaker is open.")
    {
        StepId = stepId;
        MaxRevisions = maxRevisions;
    }

    public Guid StepId { get; }

    public int MaxRevisions { get; }
}

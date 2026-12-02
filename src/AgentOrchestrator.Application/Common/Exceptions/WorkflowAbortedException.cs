namespace AgentOrchestrator.Application.Common.Exceptions;

/// <summary>Unwinds the engine after a human aborted the workflow (the run is already cancelled).</summary>
public sealed class WorkflowAbortedException : Exception
{
    public WorkflowAbortedException(Guid workflowRunId, string reason)
        : base(reason)
    {
        WorkflowRunId = workflowRunId;
    }

    public Guid WorkflowRunId { get; }
}

/// <summary>Raised when a step's circuit breaker trips and the policy says to fail the workflow.</summary>
public sealed class CircuitBreakerOpenException : Exception
{
    public CircuitBreakerOpenException(Guid stepId, string stepTitle, int revisions)
        : base($"Circuit breaker opened for '{stepTitle}' after {revisions} revision(s); the workflow is configured to fail.")
    {
        StepId = stepId;
    }

    public Guid StepId { get; }
}

namespace AgentOrchestrator.Domain.Enums;

/// <summary>What happens when a step exhausts its revision budget.</summary>
public enum CircuitBreakerAction
{
    /// <summary>Accept the latest output (flagged with a warning) and continue.</summary>
    AcceptLastOutput = 0,

    /// <summary>Escalate to a human decision regardless of the step's approval setting.</summary>
    EscalateToHuman = 1,

    /// <summary>Fail the whole workflow.</summary>
    FailWorkflow = 2,
}

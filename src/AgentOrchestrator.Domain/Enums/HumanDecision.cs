namespace AgentOrchestrator.Domain.Enums;

/// <summary>Possible answers at a human-in-the-loop checkpoint.</summary>
public enum HumanDecision
{
    /// <summary>Accept the step output and continue the workflow.</summary>
    Approve = 0,

    /// <summary>Send the step back to its agent with written feedback.</summary>
    Revise = 1,

    /// <summary>Stop the whole workflow.</summary>
    Abort = 2,
}

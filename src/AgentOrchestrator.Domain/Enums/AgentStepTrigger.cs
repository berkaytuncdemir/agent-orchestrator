namespace AgentOrchestrator.Domain.Enums;

/// <summary>Triggers that move an agent step through <see cref="AgentStepStatus"/>.</summary>
public enum AgentStepTrigger
{
    /// <summary>The agent starts producing output.</summary>
    Start,

    /// <summary>A critic step starts reviewing (critic steps go directly Idle → Reviewing).</summary>
    BeginReview,

    /// <summary>The agent produced output and hands it to the critic.</summary>
    SubmitForReview,

    /// <summary>The critic sends the output back for another iteration (guarded by the circuit breaker).</summary>
    RequestRevision,

    /// <summary>Review passed or the circuit breaker escalated the step to a human.</summary>
    RequireHumanApproval,

    /// <summary>The step finished successfully.</summary>
    Complete,

    /// <summary>A human approved the step.</summary>
    HumanApprove,

    /// <summary>A human asked for a revision with written feedback.</summary>
    HumanRevise,

    Fail,
    Skip,
}

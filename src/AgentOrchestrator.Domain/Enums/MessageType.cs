namespace AgentOrchestrator.Domain.Enums;

/// <summary>Kinds of entries in the agent conversation / telemetry log.</summary>
public enum MessageType
{
    /// <summary>A reasoning step the agent chose to expose.</summary>
    Thought = 0,

    /// <summary>The (intermediate) work product of an agent.</summary>
    Output = 1,

    /// <summary>One agent hands context to another.</summary>
    Handoff = 2,

    /// <summary>Critic feedback sent back to the author.</summary>
    Review = 3,

    /// <summary>Feedback written by a human through the approval gate.</summary>
    HumanFeedback = 4,

    /// <summary>Informational message from the engine.</summary>
    System = 5,

    /// <summary>Warning from the engine (e.g. circuit breaker tripped).</summary>
    Warning = 6,

    /// <summary>An error that occurred while executing a step.</summary>
    Error = 7,
}

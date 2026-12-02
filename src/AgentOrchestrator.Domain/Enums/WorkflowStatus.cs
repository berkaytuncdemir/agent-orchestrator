namespace AgentOrchestrator.Domain.Enums;

/// <summary>Lifecycle of a <see cref="Entities.WorkflowRun"/>.</summary>
public enum WorkflowStatus
{
    /// <summary>Created and queued, not yet picked up by a worker.</summary>
    Pending = 0,

    /// <summary>The orchestrator agent is decomposing the goal into a plan.</summary>
    Planning = 1,

    /// <summary>Specialist agents are executing plan tasks.</summary>
    Running = 2,

    /// <summary>Paused until a human approves, revises or aborts a step.</summary>
    AwaitingApproval = 3,

    /// <summary>The orchestrator is merging task outputs into the final report.</summary>
    Synthesizing = 4,

    Completed = 5,
    Failed = 6,
    Cancelled = 7,
}

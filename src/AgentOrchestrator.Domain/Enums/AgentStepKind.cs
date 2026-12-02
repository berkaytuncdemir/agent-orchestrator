namespace AgentOrchestrator.Domain.Enums;

/// <summary>What a step does inside the workflow graph.</summary>
public enum AgentStepKind
{
    /// <summary>Orchestrator turns the goal into an execution plan.</summary>
    Planning = 0,

    /// <summary>A specialist executes one planned task.</summary>
    Task = 1,

    /// <summary>The critic reviews one iteration of a task.</summary>
    Review = 2,

    /// <summary>Orchestrator merges every task output into the final report.</summary>
    Synthesis = 3,
}

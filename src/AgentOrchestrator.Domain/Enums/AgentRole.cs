namespace AgentOrchestrator.Domain.Enums;

/// <summary>Specialised agent personas taking part in a workflow.</summary>
public enum AgentRole
{
    /// <summary>Decomposes the goal into a plan and synthesises the final report.</summary>
    Orchestrator = 0,

    /// <summary>Gathers requirements, constraints, prior art and risks.</summary>
    Researcher = 1,

    /// <summary>Designs schemas, APIs and system structure.</summary>
    Architect = 2,

    /// <summary>Reviews outputs and requests revisions.</summary>
    Critic = 3,

    /// <summary>A person interacting through the human-in-the-loop gate.</summary>
    Human = 4,

    /// <summary>The engine itself (status notices, warnings).</summary>
    System = 5,
}

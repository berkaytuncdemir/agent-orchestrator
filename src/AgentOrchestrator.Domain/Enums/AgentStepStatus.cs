namespace AgentOrchestrator.Domain.Enums;

/// <summary>
/// Status of a single agent step. These values are what the live node canvas renders
/// (Idle, Thinking, Reviewing, AwaitingApproval, Completed, Failed, Skipped).
/// </summary>
public enum AgentStepStatus
{
    Idle = 0,
    Thinking = 1,
    Reviewing = 2,
    AwaitingApproval = 3,
    Completed = 4,
    Failed = 5,
    Skipped = 6,
}

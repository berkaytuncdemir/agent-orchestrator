using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Domain.ValueObjects;

/// <summary>
/// One task of an execution plan, as accepted by <see cref="Entities.WorkflowRun.AcceptPlan"/>.
/// <see cref="DependsOn"/> references other tasks by <see cref="Key"/>.
/// </summary>
public sealed record PlannedTask(
    string Key,
    AgentRole Role,
    string Title,
    string Instruction,
    IReadOnlyList<string> DependsOn,
    bool RequiresHumanApproval);

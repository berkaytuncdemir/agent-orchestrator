namespace AgentOrchestrator.Domain.Enums;

/// <summary>Triggers that move a workflow through <see cref="WorkflowStatus"/>.</summary>
public enum WorkflowTrigger
{
    StartPlanning,
    PlanAccepted,
    RequestApproval,
    ApprovalResolved,
    BeginSynthesis,
    Complete,
    Fail,
    Cancel,
}

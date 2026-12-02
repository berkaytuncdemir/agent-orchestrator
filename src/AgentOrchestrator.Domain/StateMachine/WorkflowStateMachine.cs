using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Domain.StateMachine;

/// <summary>
/// Lifecycle of a workflow run.
/// <code>
/// Pending ─StartPlanning→ Planning ─PlanAccepted→ Running ─BeginSynthesis[all tasks done]→ Synthesizing ─Complete→ Completed
///                                                  │  ▲
///                                   RequestApproval│  │ApprovalResolved
///                                                  ▼  │
///                                            AwaitingApproval
/// (any non-terminal) ─Fail→ Failed   (any non-terminal) ─Cancel→ Cancelled
/// </code>
/// </summary>
public static class WorkflowStateMachine
{
    public static StateMachineDefinition<WorkflowStatus, WorkflowTrigger, WorkflowRun> Definition { get; } = Build();

    private static StateMachineDefinition<WorkflowStatus, WorkflowTrigger, WorkflowRun> Build()
    {
        var builder = new StateMachineBuilder<WorkflowStatus, WorkflowTrigger, WorkflowRun>("Workflow");

        builder.Configure(WorkflowStatus.Pending)
            .Permit(WorkflowTrigger.StartPlanning, WorkflowStatus.Planning)
            .Permit(WorkflowTrigger.Fail, WorkflowStatus.Failed)
            .Permit(WorkflowTrigger.Cancel, WorkflowStatus.Cancelled);

        builder.Configure(WorkflowStatus.Planning)
            .PermitIf(
                WorkflowTrigger.PlanAccepted,
                WorkflowStatus.Running,
                run => run.Steps.Any(s => s.Kind == AgentStepKind.Task),
                "plan contains at least one task")
            .Permit(WorkflowTrigger.Fail, WorkflowStatus.Failed)
            .Permit(WorkflowTrigger.Cancel, WorkflowStatus.Cancelled);

        builder.Configure(WorkflowStatus.Running)
            .PermitIf(
                WorkflowTrigger.RequestApproval,
                WorkflowStatus.AwaitingApproval,
                run => run.PendingApprovalStepId.HasValue,
                "a step is waiting for approval")
            .PermitIf(
                WorkflowTrigger.BeginSynthesis,
                WorkflowStatus.Synthesizing,
                run => run.Steps.Where(s => s.Kind == AgentStepKind.Task).All(s => s.Status == AgentStepStatus.Completed),
                "every task step is completed")
            .Permit(WorkflowTrigger.Fail, WorkflowStatus.Failed)
            .Permit(WorkflowTrigger.Cancel, WorkflowStatus.Cancelled);

        builder.Configure(WorkflowStatus.AwaitingApproval)
            .PermitIf(
                WorkflowTrigger.ApprovalResolved,
                WorkflowStatus.Running,
                run => run.PendingApprovalStepId is null,
                "no step is waiting for approval")
            .Permit(WorkflowTrigger.Fail, WorkflowStatus.Failed)
            .Permit(WorkflowTrigger.Cancel, WorkflowStatus.Cancelled);

        builder.Configure(WorkflowStatus.Synthesizing)
            .Permit(WorkflowTrigger.Complete, WorkflowStatus.Completed)
            .Permit(WorkflowTrigger.Fail, WorkflowStatus.Failed)
            .Permit(WorkflowTrigger.Cancel, WorkflowStatus.Cancelled);

        builder.Terminal(WorkflowStatus.Completed, WorkflowStatus.Failed, WorkflowStatus.Cancelled);

        return builder.Build();
    }
}

using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Domain.StateMachine;

/// <summary>
/// Lifecycle of an agent step, including the critic revision loop and its circuit breaker.
/// <code>
///            Start                SubmitForReview             Complete
///   Idle ───────────→ Thinking ──────────────────→ Reviewing ─────────→ Completed
///    │                  ▲  ▲  RequestRevision        │                      ▲
///    │ BeginReview      │  └──[revisions &lt; max]─────┘                      │
///    └──────────────→ Reviewing          RequireHumanApproval │            HumanApprove
///                       │  HumanRevise [human revisions &lt; max]▼              │
///                       └───────────────────────────── AwaitingApproval ─────┘
/// (any non-terminal) ─Fail→ Failed    (any non-terminal) ─Skip→ Skipped
/// </code>
/// </summary>
public static class AgentStepStateMachine
{
    public const string RevisionGuard = "revision budget not exhausted (circuit breaker closed)";
    public const string HumanRevisionGuard = "human revision budget not exhausted";

    public static StateMachineDefinition<AgentStepStatus, AgentStepTrigger, AgentStep> Definition { get; } = Build();

    private static StateMachineDefinition<AgentStepStatus, AgentStepTrigger, AgentStep> Build()
    {
        var builder = new StateMachineBuilder<AgentStepStatus, AgentStepTrigger, AgentStep>("AgentStep");

        builder.Configure(AgentStepStatus.Idle)
            .Permit(AgentStepTrigger.Start, AgentStepStatus.Thinking)
            .Permit(AgentStepTrigger.BeginReview, AgentStepStatus.Reviewing)
            .Permit(AgentStepTrigger.Fail, AgentStepStatus.Failed)
            .Permit(AgentStepTrigger.Skip, AgentStepStatus.Skipped);

        builder.Configure(AgentStepStatus.Thinking)
            .Permit(AgentStepTrigger.SubmitForReview, AgentStepStatus.Reviewing)
            .Permit(AgentStepTrigger.Complete, AgentStepStatus.Completed)
            .Permit(AgentStepTrigger.Fail, AgentStepStatus.Failed)
            .Permit(AgentStepTrigger.Skip, AgentStepStatus.Skipped);

        builder.Configure(AgentStepStatus.Reviewing)
            .Permit(AgentStepTrigger.Complete, AgentStepStatus.Completed)
            .PermitIf(AgentStepTrigger.RequestRevision, AgentStepStatus.Thinking, step => step.CanRequestRevision, RevisionGuard)
            .Permit(AgentStepTrigger.RequireHumanApproval, AgentStepStatus.AwaitingApproval)
            .Permit(AgentStepTrigger.Fail, AgentStepStatus.Failed)
            .Permit(AgentStepTrigger.Skip, AgentStepStatus.Skipped);

        builder.Configure(AgentStepStatus.AwaitingApproval)
            .Permit(AgentStepTrigger.HumanApprove, AgentStepStatus.Completed)
            .PermitIf(AgentStepTrigger.HumanRevise, AgentStepStatus.Thinking, step => step.CanRequestHumanRevision, HumanRevisionGuard)
            .Permit(AgentStepTrigger.Fail, AgentStepStatus.Failed)
            .Permit(AgentStepTrigger.Skip, AgentStepStatus.Skipped);

        builder.Terminal(AgentStepStatus.Completed, AgentStepStatus.Failed, AgentStepStatus.Skipped);

        return builder.Build();
    }
}

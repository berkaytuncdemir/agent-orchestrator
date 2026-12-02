using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.Events;
using AgentOrchestrator.Domain.Exceptions;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.UnitTests.Domain;

public class WorkflowRunTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static WorkflowRun NewRun(ExecutionPolicy? policy = null) =>
        WorkflowRun.Create(Guid.NewGuid(), "Design an e-commerce database schema and its API.", LlmProviderKind.Mock, "mock-sim-1",
            policy ?? new ExecutionPolicy(2, false, CircuitBreakerAction.AcceptLastOutput, 2), Now);

    private static PlannedTask Task(string key, AgentRole role, params string[] dependsOn) =>
        new(key, role, $"Task {key}", $"Instruction {key}", dependsOn, false);

    private static (WorkflowRun Run, IReadOnlyList<AgentStep> Tasks) PlannedRun(ExecutionPolicy? policy = null)
    {
        var run = NewRun(policy);
        var planning = run.BeginPlanning(Now);
        var tasks = run.AcceptPlan(planning.Id, new[]
        {
            Task("t1", AgentRole.Researcher),
            Task("t2", AgentRole.Architect, "t1"),
        }, "plan", "{}", Now);
        return (run, tasks);
    }

    [Fact]
    public void Create_validates_goal()
    {
        Assert.Throws<DomainException>(() =>
            WorkflowRun.Create(Guid.NewGuid(), "short", LlmProviderKind.Mock, "m", ExecutionPolicy.Default, Now));
    }

    [Fact]
    public void Create_requires_utc_timestamps()
    {
        Assert.Throws<DomainException>(() =>
            WorkflowRun.Create(Guid.NewGuid(), "A sufficiently long goal", LlmProviderKind.Mock, "m", ExecutionPolicy.Default, DateTime.Now));
    }

    [Fact]
    public void Accepting_a_plan_creates_task_steps_and_starts_running()
    {
        var (run, tasks) = PlannedRun();

        Assert.Equal(WorkflowStatus.Running, run.Status);
        Assert.Equal(2, tasks.Count);
        Assert.Equal(AgentStepStatus.Completed, run.Steps.Single(s => s.Kind == AgentStepKind.Planning).Status);
        Assert.Equal(new[] { tasks[0].Id }, tasks[1].DependsOn);
        Assert.Equal(new[] { "t1", "t2" }, run.GetExecutionOrder().Select(s => s.TaskKey));
    }

    [Theory]
    [InlineData("t2")] // forward reference
    [InlineData("t1")] // self reference
    [InlineData("zz")] // unknown
    public void Plan_rejects_invalid_dependencies(string dependency)
    {
        var run = NewRun();
        var planning = run.BeginPlanning(Now);
        Assert.Throws<DomainException>(() => run.AcceptPlan(planning.Id, new[]
        {
            Task("t1", AgentRole.Researcher, dependency),
            Task("t2", AgentRole.Architect),
        }, "plan", "{}", Now));
    }

    [Fact]
    public void Plan_rejects_non_specialist_roles()
    {
        var run = NewRun();
        var planning = run.BeginPlanning(Now);
        Assert.Throws<DomainException>(() =>
            run.AcceptPlan(planning.Id, new[] { Task("t1", AgentRole.Critic) }, "plan", "{}", Now));
    }

    [Fact]
    public void Architecture_tasks_require_approval_when_policy_says_so()
    {
        var (_, tasks) = PlannedRun(new ExecutionPolicy(2, true, CircuitBreakerAction.AcceptLastOutput, 2));
        Assert.False(tasks[0].RequiresHumanApproval);
        Assert.True(tasks[1].RequiresHumanApproval);
    }

    [Fact]
    public void Task_cannot_start_before_its_dependencies_complete()
    {
        var (run, tasks) = PlannedRun();
        Assert.Throws<DomainException>(() => run.StartStep(tasks[1].Id, Now));
    }

    [Fact]
    public void Revision_loop_is_bounded_by_the_circuit_breaker()
    {
        var (run, tasks) = PlannedRun();
        var task = tasks[0];
        run.StartStep(task.Id, Now);

        for (var i = 0; i < 2; i++)
        {
            run.RecordStepOutput(task.Id, "output", null, Now);
            run.SubmitForReview(task.Id, Now);
            run.RequestRevision(task.Id, "fix it", Now);
        }

        run.RecordStepOutput(task.Id, "output", null, Now);
        run.SubmitForReview(task.Id, Now);

        Assert.False(task.CanRequestRevision);
        Assert.Throws<RevisionLimitExceededException>(() => run.RequestRevision(task.Id, "again", Now));

        var action = run.TripCircuitBreaker(task.Id, Now);
        Assert.Equal(CircuitBreakerAction.AcceptLastOutput, action);
        Assert.True(task.CircuitBreakerTripped);
        Assert.Contains(run.DomainEvents, e => e is CircuitBreakerTrippedDomainEvent c && c.StepId == task.Id);

        run.CompleteStep(task.Id, Now);
        Assert.Equal(AgentStepStatus.Completed, task.Status);
        Assert.Equal(2, task.RevisionCount);
    }

    [Fact]
    public void Human_approval_pauses_and_resumes_the_run()
    {
        var (run, tasks) = PlannedRun();
        var task = tasks[0];
        run.StartStep(task.Id, Now);
        run.RecordStepOutput(task.Id, "output", null, Now);
        run.SubmitForReview(task.Id, Now);

        run.RequestHumanApproval(task.Id, Now);
        Assert.Equal(WorkflowStatus.AwaitingApproval, run.Status);
        Assert.Equal(task.Id, run.PendingApprovalStepId);

        Assert.Throws<DomainException>(() => run.ResolveHumanApproval(task.Id, HumanDecision.Revise, "  ", Now));

        run.ResolveHumanApproval(task.Id, HumanDecision.Revise, "Add soft deletes.", Now);
        Assert.Equal(WorkflowStatus.Running, run.Status);
        Assert.Equal(AgentStepStatus.Thinking, task.Status);
        Assert.Equal(1, task.HumanRevisionCount);
        Assert.Equal("Add soft deletes.", task.LastFeedback);
    }

    [Fact]
    public void Human_abort_cancels_the_run_and_skips_remaining_steps()
    {
        var (run, tasks) = PlannedRun();
        var task = tasks[0];
        run.StartStep(task.Id, Now);
        run.RecordStepOutput(task.Id, "output", null, Now);
        run.SubmitForReview(task.Id, Now);
        run.RequestHumanApproval(task.Id, Now);

        run.ResolveHumanApproval(task.Id, HumanDecision.Abort, null, Now);

        Assert.Equal(WorkflowStatus.Cancelled, run.Status);
        Assert.Equal(AgentStepStatus.Skipped, task.Status);
        Assert.Equal(AgentStepStatus.Skipped, tasks[1].Status);
        Assert.Null(run.PendingApprovalStepId);
    }

    [Fact]
    public void Synthesis_requires_every_task_to_be_completed()
    {
        var (run, _) = PlannedRun();
        Assert.Throws<InvalidStateTransitionException>(() => run.BeginSynthesis(Now));
    }

    [Fact]
    public void Fail_is_idempotent_and_fails_active_steps()
    {
        var (run, tasks) = PlannedRun();
        run.StartStep(tasks[0].Id, Now);

        Assert.True(run.Fail("boom", Now));
        Assert.False(run.Fail("again", Now));
        Assert.Equal(AgentStepStatus.Failed, tasks[0].Status);
        Assert.Equal(AgentStepStatus.Skipped, tasks[1].Status);
        Assert.Equal("boom", run.FailureReason);
    }

    [Fact]
    public void Messages_get_gap_free_sequence_numbers_and_usage_accumulates()
    {
        var (run, tasks) = PlannedRun();
        var first = run.RecordMessage(tasks[0].Id, AgentRole.Researcher, null, MessageType.Thought, "a", Now);
        var second = run.RecordMessage(null, AgentRole.System, null, MessageType.System, "b", Now);
        Assert.Equal(first.Sequence + 1, second.Sequence);

        run.RecordUsage(tasks[0].Id, "m", new TokenUsage(100, 50, 0.01m), 1200, Now);
        run.RecordUsage(tasks[0].Id, "m", new TokenUsage(10, 5, 0.001m), 300, Now);
        Assert.Equal(165, run.TotalUsage.TotalTokens);
        Assert.Equal(0.011m, run.TotalUsage.EstimatedCostUsd);
        Assert.Equal(1500, tasks[0].TotalLatencyMs);
    }

    [Fact]
    public void Status_events_are_raised_in_order()
    {
        var (run, _) = PlannedRun();
        var statuses = run.DomainEvents.OfType<WorkflowStatusChangedDomainEvent>().Select(e => e.To).ToList();
        Assert.Equal(new[] { WorkflowStatus.Planning, WorkflowStatus.Running }, statuses);
        Assert.IsType<WorkflowCreatedDomainEvent>(run.DomainEvents.First());
    }
}

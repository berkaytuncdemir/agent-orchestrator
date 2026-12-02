using AgentOrchestrator.Application.Orchestration;
using AgentOrchestrator.Application.Realtime;
using AgentOrchestrator.Application.Workflows;
using AgentOrchestrator.Application.Workflows.Requests;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.UnitTests.Fakes;

namespace AgentOrchestrator.UnitTests.Application;

public class WorkflowEngineTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static async Task<WorkflowRun> CreateAndRunAsync(TestHost host, CreateWorkflowRequest? request = null)
    {
        var service = host.Get<IWorkflowService>();
        var created = await service.CreateAsync(request ?? new CreateWorkflowRequest
        {
            Goal = "Design the database schema for an e-commerce platform and document its API.",
            RequireApprovalForArchitecture = false,
        }, CancellationToken.None);

        var queued = await host.Queue.DequeueAsync(CancellationToken.None);
        Assert.Equal(created.Id, queued);

        await host.Get<IWorkflowEngine>().ExecuteAsync(queued, CancellationToken.None).WaitAsync(Timeout);
        return (await host.Store.GetAsync(queued, CancellationToken.None))!;
    }

    [Fact]
    public async Task Happy_path_plans_executes_reviews_and_synthesizes()
    {
        using var host = new TestHost();

        var run = await CreateAndRunAsync(host);

        Assert.Equal(WorkflowStatus.Completed, run.Status);
        Assert.Contains("# Final report", run.FinalOutput, StringComparison.Ordinal);
        Assert.All(run.Steps, s => Assert.Equal(AgentStepStatus.Completed, s.Status));
        Assert.Equal(
            new[] { AgentStepKind.Planning, AgentStepKind.Task, AgentStepKind.Task, AgentStepKind.Review, AgentStepKind.Review, AgentStepKind.Synthesis }.OrderBy(k => k),
            run.Steps.Select(s => s.Kind).OrderBy(k => k));

        // 1 plan + 2 tasks + 2 reviews + 1 synthesis, each 1000 prompt + 500 completion tokens.
        Assert.Equal(6 * 1_500, run.TotalUsage.TotalTokens);
        Assert.True(run.TotalUsage.EstimatedCostUsd > 0);

        var statuses = host.Publisher.Events.OfType<WorkflowStatusChangedEvent>().Select(e => e.To).ToList();
        Assert.Equal(
            new[] { WorkflowStatus.Planning, WorkflowStatus.Running, WorkflowStatus.Synthesizing, WorkflowStatus.Completed },
            statuses);
        Assert.Contains(host.Publisher.Events, e => e is MessageRecordedEvent m && m.Message.Type == MessageType.Thought);
        Assert.Contains(host.Publisher.Events, e => e is TokenUsageEvent);
    }

    [Fact]
    public async Task Critic_revisions_feed_back_into_the_specialist()
    {
        using var host = new TestHost();
        host.Llm.RejectionsPerTask = 1;

        var run = await CreateAndRunAsync(host);

        Assert.Equal(WorkflowStatus.Completed, run.Status);
        Assert.All(run.Steps.Where(s => s.Kind == AgentStepKind.Task), t => Assert.Equal(1, t.RevisionCount));
        Assert.Equal(4, run.Steps.Count(s => s.Kind == AgentStepKind.Review));
        Assert.Contains(host.Llm.Requests, r => r.Messages[0].Content.Contains("feedback from the Critic", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Circuit_breaker_accepts_last_output_after_max_revisions()
    {
        using var host = new TestHost(o => o.MaxRevisions = 2);
        host.Llm.CriticAlwaysRejects = true;

        var run = await CreateAndRunAsync(host);

        Assert.Equal(WorkflowStatus.Completed, run.Status);
        var tasks = run.Steps.Where(s => s.Kind == AgentStepKind.Task).ToList();
        Assert.All(tasks, t =>
        {
            Assert.True(t.CircuitBreakerTripped);
            Assert.Equal(2, t.RevisionCount);
            Assert.Equal(3, t.AttemptCount);
        });
        Assert.Equal(2, host.Publisher.Events.OfType<CircuitBreakerTrippedEvent>().Count());
        Assert.Contains(run.Messages, m => m.Type == MessageType.Warning);
    }

    [Fact]
    public async Task Circuit_breaker_can_fail_the_workflow()
    {
        using var host = new TestHost(o =>
        {
            o.MaxRevisions = 1;
            o.CircuitBreakerAction = CircuitBreakerAction.FailWorkflow;
        });
        host.Llm.CriticAlwaysRejects = true;

        var run = await CreateAndRunAsync(host);

        Assert.Equal(WorkflowStatus.Failed, run.Status);
        Assert.Contains("Circuit breaker", run.FailureReason, StringComparison.Ordinal);
        Assert.Contains(run.Steps, s => s.Status == AgentStepStatus.Skipped);
    }

    [Fact]
    public async Task Malformed_json_is_repaired_with_a_follow_up_prompt()
    {
        using var host = new TestHost();
        host.Llm.MalformedResponses = 1;

        var run = await CreateAndRunAsync(host);

        Assert.Equal(WorkflowStatus.Completed, run.Status);
        Assert.Contains(host.Llm.Requests, r => r.Messages.Count == 3 && r.Context.Attempt == 2);
    }

    [Fact]
    public async Task Persistent_schema_violations_fail_the_workflow()
    {
        using var host = new TestHost(o => o.MaxStructuredOutputRetries = 1);
        host.Llm.MalformedResponses = 100;

        var run = await CreateAndRunAsync(host);

        Assert.Equal(WorkflowStatus.Failed, run.Status);
        Assert.Contains("Orchestrator", run.FailureReason, StringComparison.Ordinal);
        Assert.Contains(run.Messages, m => m.Type == MessageType.Error);
    }

    [Fact]
    public async Task Human_in_the_loop_revise_then_approve()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();
        var created = await service.CreateAsync(new CreateWorkflowRequest
        {
            Goal = "Design the database schema for an e-commerce platform and document its API.",
            RequireApprovalForArchitecture = true,
        }, CancellationToken.None);
        var id = await host.Queue.DequeueAsync(CancellationToken.None);

        var firstRequest = host.Publisher.WaitForAsync<ApprovalRequestedEvent>(Timeout);
        var execution = host.Get<IWorkflowEngine>().ExecuteAsync(id, CancellationToken.None);

        var approval = await firstRequest;
        Assert.Equal(AgentRole.Architect, approval.Role);
        Assert.Equal(WorkflowStatus.AwaitingApproval, (await service.GetAsync(id, CancellationToken.None)).Status);

        var secondRequest = host.Publisher.WaitForAsync<ApprovalRequestedEvent>(Timeout);
        await service.SubmitApprovalAsync(id, new SubmitApprovalRequest
        {
            StepId = approval.StepId,
            Decision = HumanDecision.Revise,
            Feedback = "Add an audit_log table.",
        }, CancellationToken.None);

        var again = await secondRequest;
        Assert.Equal(approval.StepId, again.StepId);
        await service.SubmitApprovalAsync(id, new SubmitApprovalRequest { StepId = again.StepId, Decision = HumanDecision.Approve }, CancellationToken.None);

        await execution.WaitAsync(Timeout);
        var run = (await host.Store.GetAsync(created.Id, CancellationToken.None))!;
        Assert.Equal(WorkflowStatus.Completed, run.Status);
        Assert.Equal(1, run.GetStep(approval.StepId).HumanRevisionCount);
        Assert.Contains(run.Messages, m => m.Type == MessageType.HumanFeedback && m.Content == "Add an audit_log table.");
        Assert.Contains(host.Llm.Requests, r => r.Messages[0].Content.Contains("feedback from a human reviewer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Human_abort_cancels_the_workflow()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();
        await service.CreateAsync(new CreateWorkflowRequest
        {
            Goal = "Design the database schema for an e-commerce platform and document its API.",
            RequireApprovalForArchitecture = true,
        }, CancellationToken.None);
        var id = await host.Queue.DequeueAsync(CancellationToken.None);

        var request = host.Publisher.WaitForAsync<ApprovalRequestedEvent>(Timeout);
        var execution = host.Get<IWorkflowEngine>().ExecuteAsync(id, CancellationToken.None);
        var approval = await request;

        await service.SubmitApprovalAsync(id, new SubmitApprovalRequest { StepId = approval.StepId, Decision = HumanDecision.Abort, Feedback = "Wrong direction." }, CancellationToken.None);
        await execution.WaitAsync(Timeout);

        var run = (await host.Store.GetAsync(id, CancellationToken.None))!;
        Assert.Equal(WorkflowStatus.Cancelled, run.Status);
        Assert.Contains("Wrong direction.", run.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_a_waiting_workflow_stops_the_engine()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();
        await service.CreateAsync(new CreateWorkflowRequest
        {
            Goal = "Design the database schema for an e-commerce platform and document its API.",
            RequireApprovalForArchitecture = true,
        }, CancellationToken.None);
        var id = await host.Queue.DequeueAsync(CancellationToken.None);

        var request = host.Publisher.WaitForAsync<ApprovalRequestedEvent>(Timeout);
        var execution = host.Get<IWorkflowEngine>().ExecuteAsync(id, CancellationToken.None);
        await request;

        await service.CancelAsync(id, new CancelWorkflowRequest { Reason = "Not needed." }, CancellationToken.None);
        await execution.WaitAsync(Timeout);

        var run = (await host.Store.GetAsync(id, CancellationToken.None))!;
        Assert.Equal(WorkflowStatus.Cancelled, run.Status);
        Assert.Equal("Not needed.", run.FailureReason);
        Assert.False(host.Get<IWorkflowExecutionRegistry>().IsRunning(id));
    }

    [Fact]
    public async Task Approval_timeout_aborts_the_workflow()
    {
        using var host = new TestHost(o => o.HumanApprovalTimeout = TimeSpan.FromMilliseconds(200));

        var run = await CreateAndRunAsync(host, new CreateWorkflowRequest
        {
            Goal = "Design the database schema for an e-commerce platform and document its API.",
            RequireApprovalForArchitecture = true,
        });

        Assert.Equal(WorkflowStatus.Cancelled, run.Status);
    }
}

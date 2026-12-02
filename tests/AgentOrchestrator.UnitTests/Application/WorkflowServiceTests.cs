using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Application.Workflows;
using AgentOrchestrator.Application.Workflows.Requests;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.UnitTests.Fakes;

namespace AgentOrchestrator.UnitTests.Application;

public class WorkflowServiceTests
{
    [Fact]
    public async Task Unconfigured_real_provider_falls_back_to_simulation()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();

        var created = await service.CreateAsync(new CreateWorkflowRequest
        {
            Goal = "Analyse security risks of a payments API.",
            Provider = LlmProviderKind.Anthropic,
            Model = "claude-opus-5-5",
        }, CancellationToken.None);

        Assert.Equal(LlmProviderKind.Mock, created.Provider);
        Assert.Equal("mock-sim-1", created.Model);
        Assert.Equal(WorkflowStatus.Pending, created.Status);
        Assert.Equal(1, host.Queue.Count);

        var messages = await service.GetMessagesAsync(created.Id, 0, 100, CancellationToken.None);
        Assert.Contains(messages, m => m.Type == MessageType.Warning);
    }

    [Fact]
    public async Task Configured_provider_keeps_requested_model()
    {
        using var host = new TestHost();
        host.Llm.ConfiguredProviders.Add(LlmProviderKind.Anthropic);
        var service = host.Get<IWorkflowService>();

        var created = await service.CreateAsync(new CreateWorkflowRequest
        {
            Goal = "Analyse security risks of a payments API.",
            Provider = LlmProviderKind.Anthropic,
            Model = "claude-sonnet-5-5",
        }, CancellationToken.None);

        Assert.Equal(LlmProviderKind.Anthropic, created.Provider);
        Assert.Equal("claude-sonnet-5-5", created.Model);
    }

    [Fact]
    public async Task Invalid_requests_are_rejected_with_field_errors()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();

        var ex = await Assert.ThrowsAsync<RequestValidationException>(() =>
            service.CreateAsync(new CreateWorkflowRequest { Goal = "hi", MaxRevisions = 99 }, CancellationToken.None));

        Assert.Contains("Goal", ex.Errors.Keys);
        Assert.Contains("MaxRevisions", ex.Errors.Keys);
    }

    [Fact]
    public async Task Approval_for_a_workflow_that_is_not_waiting_conflicts()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();
        var created = await service.CreateAsync(new CreateWorkflowRequest { Goal = "Analyse security risks of a payments API." }, CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() => service.SubmitApprovalAsync(created.Id,
            new SubmitApprovalRequest { StepId = Guid.NewGuid(), Decision = HumanDecision.Approve }, CancellationToken.None));
    }

    [Fact]
    public async Task Unknown_workflow_is_not_found()
    {
        using var host = new TestHost();
        await Assert.ThrowsAsync<NotFoundException>(() => host.Get<IWorkflowService>().GetAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Pending_workflow_can_be_cancelled_before_it_runs()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();
        var created = await service.CreateAsync(new CreateWorkflowRequest { Goal = "Analyse security risks of a payments API." }, CancellationToken.None);

        await service.CancelAsync(created.Id, new CancelWorkflowRequest(), CancellationToken.None);

        Assert.Equal(WorkflowStatus.Cancelled, (await service.GetAsync(created.Id, CancellationToken.None)).Status);
        await Assert.ThrowsAsync<ConflictException>(() => service.CancelAsync(created.Id, new CancelWorkflowRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task Recovery_requeues_pending_runs()
    {
        using var host = new TestHost();
        var service = host.Get<IWorkflowService>();
        await service.CreateAsync(new CreateWorkflowRequest { Goal = "Analyse security risks of a payments API." }, CancellationToken.None);
        await host.Queue.DequeueAsync(CancellationToken.None);

        var recovered = await service.RecoverInterruptedAsync(CancellationToken.None);

        Assert.Equal(1, recovered);
        Assert.Equal(1, host.Queue.Count);
    }

    [Fact]
    public void Provider_status_lists_every_provider()
    {
        using var host = new TestHost();
        var providers = host.Get<IWorkflowService>().GetProviders();
        Assert.Equal(3, providers.Count);
        Assert.True(providers.Single(p => p.Provider == LlmProviderKind.Mock).Configured);
        Assert.False(providers.Single(p => p.Provider == LlmProviderKind.OpenAI).Configured);
    }
}

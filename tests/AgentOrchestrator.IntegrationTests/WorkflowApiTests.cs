using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.IntegrationTests;

public sealed class WorkflowApiTests : IClassFixture<OrchestratorApiFactory>
{
    private const string Goal = "E-ticaret mikroservis mimarisi için veritabanı şemasını tasarla, güvenlik risklerini analiz et ve API uç noktalarını dokümante et";
    private readonly OrchestratorApiFactory _factory;

    public WorkflowApiTests(OrchestratorApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Workflow_runs_end_to_end_through_human_approvals()
    {
        var client = _factory.CreateClient();
        var created = await client.CreateAsync(new { goal = Goal });
        Assert.Equal(WorkflowStatus.Pending, created.Status);
        Assert.Equal(LlmProviderKind.Mock, created.Provider);

        // Approve every checkpoint (architecture tasks) until the run finishes.
        var workflow = await client.WaitForAsync(created.Id, WorkflowStatus.AwaitingApproval, WorkflowStatus.Completed, WorkflowStatus.Failed);
        var approvals = 0;
        while (workflow.Status == WorkflowStatus.AwaitingApproval)
        {
            var response = await client.PostAsJsonAsync($"/api/workflows/{created.Id}/approvals",
                new { stepId = workflow.PendingApprovalStepId, decision = "Approve" }, ApiClient.Json);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            approvals++;

            var stepId = workflow.PendingApprovalStepId;
            do
            {
                workflow = await client.WaitForAsync(created.Id, WorkflowStatus.AwaitingApproval, WorkflowStatus.Completed, WorkflowStatus.Failed);
            }
            while (workflow.Status == WorkflowStatus.AwaitingApproval && workflow.PendingApprovalStepId == stepId);
        }

        Assert.Equal(WorkflowStatus.Completed, workflow.Status);
        Assert.Equal(2, approvals);
        Assert.StartsWith("# Nihai Rapor", workflow.FinalOutput, StringComparison.Ordinal);
        Assert.All(workflow.Steps, s => Assert.Equal(AgentStepStatus.Completed, s.Status));
        Assert.Equal(4, workflow.Steps.Count(s => s.Kind == AgentStepKind.Task));
        Assert.True(workflow.TotalUsage.TotalTokens > 0);

        var messages = (await client.GetFromJsonAsync<List<AgentMessageDto>>($"/api/workflows/{created.Id}/messages?limit=1000", ApiClient.Json))!;
        Assert.Equal(Enumerable.Range(1, messages.Count).Select(i => (long)i), messages.Select(m => m.Sequence));
        Assert.Contains(messages, m => m.Type == MessageType.Thought);
        Assert.Contains(messages, m => m.Type == MessageType.Handoff);

        var tail = (await client.GetFromJsonAsync<List<AgentMessageDto>>($"/api/workflows/{created.Id}/messages?afterSequence={messages.Count - 2}", ApiClient.Json))!;
        Assert.Equal(2, tail.Count);

        var metrics = (await client.GetFromJsonAsync<WorkflowMetricsDto>($"/api/workflows/{created.Id}/metrics", ApiClient.Json))!;
        Assert.Equal(workflow.TotalUsage.TotalTokens, metrics.ByRole.Sum(r => r.Usage.TotalTokens));
        Assert.Contains(metrics.ByRole, r => r.Role == AgentRole.Critic);

        var list = (await client.GetFromJsonAsync<PagedResult<WorkflowSummaryDto>>("/api/workflows?pageSize=50", ApiClient.Json))!;
        Assert.Contains(list.Items, w => w.Id == created.Id && w.CompletedTaskCount == 4);
    }

    [Fact]
    public async Task Human_revision_is_sent_back_to_the_agent()
    {
        var client = _factory.CreateClient();
        var created = await client.CreateAsync(new { goal = "Design the database schema for an online shop with a relational data model" });
        var paused = await client.WaitForAsync(created.Id, WorkflowStatus.AwaitingApproval);
        var stepId = paused.PendingApprovalStepId!.Value;

        var revise = await client.PostAsJsonAsync($"/api/workflows/{created.Id}/approvals",
            new { stepId, decision = "Revise", feedback = "Add an audit_log table." }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.Accepted, revise.StatusCode);

        WorkflowDetailDto again;
        do
        {
            again = await client.WaitForAsync(created.Id, WorkflowStatus.AwaitingApproval);
        }
        while (again.Steps.Single(s => s.Id == stepId).HumanRevisionCount == 0);

        var step = again.Steps.Single(s => s.Id == stepId);
        Assert.Equal(2, step.AttemptCount);
        Assert.Contains("Add an audit_log table.", step.Output, StringComparison.Ordinal);

        await client.PostAsJsonAsync($"/api/workflows/{created.Id}/cancel", new { reason = "done testing" }, ApiClient.Json);
        var cancelled = await client.WaitForAsync(created.Id, WorkflowStatus.Cancelled);
        Assert.Equal("done testing", cancelled.FailureReason);
    }

    [Fact]
    public async Task Errors_are_returned_as_problem_details()
    {
        var client = _factory.CreateClient();

        var invalid = await client.PostAsJsonAsync("/api/workflows", new { goal = "short", maxRevisions = 50 }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType!.MediaType);
        using (var problem = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync()))
        {
            var errors = problem.RootElement.GetProperty("errors");
            Assert.True(errors.TryGetProperty("Goal", out _));
            Assert.True(errors.TryGetProperty("MaxRevisions", out _));
            Assert.True(problem.RootElement.TryGetProperty("traceId", out _));
        }

        var missing = await client.GetAsync($"/api/workflows/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // The data-model task is gated on approval by the planner, so the run pauses; cancelling it
        // gives a terminal run on which further approvals and cancellations must conflict.
        var created = await client.CreateAsync(new { goal = Goal, requireApprovalForArchitecture = false });
        var paused = await client.WaitForAsync(created.Id, WorkflowStatus.AwaitingApproval, WorkflowStatus.Completed);
        if (paused.Status == WorkflowStatus.AwaitingApproval)
        {
            var cancel = await client.PostAsync($"/api/workflows/{created.Id}/cancel", null);
            Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
            await client.WaitForAsync(created.Id, WorkflowStatus.Cancelled);
        }

        var conflict = await client.PostAsJsonAsync($"/api/workflows/{created.Id}/approvals", new { stepId = Guid.NewGuid(), decision = "Approve" }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var cancelFinished = await client.PostAsync($"/api/workflows/{created.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelFinished.StatusCode);
    }

    [Fact]
    public async Task Provider_keys_can_be_set_and_cleared_at_runtime()
    {
        var client = _factory.CreateClientFor("test-admin", "Admin");

        var tooShort = await client.PutAsJsonAsync("/api/providers/OpenAI/api-key", new { apiKey = "abc" }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);

        var mock = await client.PutAsJsonAsync("/api/providers/Mock/api-key", new { apiKey = "sk-0123456789abcdefghij" }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, mock.StatusCode);

        var set = await client.PutAsJsonAsync("/api/providers/Anthropic/api-key", new { apiKey = "sk-ant-0123456789abcdefghij" }, ApiClient.Json);
        set.EnsureSuccessStatusCode();
        var providers = (await set.Content.ReadFromJsonAsync<List<LlmProviderStatusDto>>(ApiClient.Json))!;
        Assert.True(providers.Single(p => p.Provider == LlmProviderKind.Anthropic).Configured);
        Assert.DoesNotContain("sk-ant", await set.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var cleared = (await (await client.DeleteAsync("/api/providers/Anthropic/api-key")).Content.ReadFromJsonAsync<List<LlmProviderStatusDto>>(ApiClient.Json))!;
        Assert.False(cleared.Single(p => p.Provider == LlmProviderKind.Anthropic).Configured);
    }

    [Fact]
    public async Task Health_endpoint_reports_database_status()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cors_allows_the_vite_dev_server()
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/workflows");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "POST");

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
    }
}

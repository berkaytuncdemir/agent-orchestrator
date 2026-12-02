using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace AgentOrchestrator.IntegrationTests;

/// <summary>
/// Race conditions on the human approval gate and SQLite write contention, exercised through the
/// real HTTP pipeline with genuinely concurrent requests.
/// </summary>
public sealed class ConcurrencyTests : IClassFixture<OrchestratorApiFactory>
{
    private const string Goal = "Design the database schema for an e-commerce platform, analyse its security risks and document the API";
    private readonly OrchestratorApiFactory _factory;

    public ConcurrencyTests(OrchestratorApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Concurrent_approvals_of_the_same_step_are_accepted_exactly_once()
    {
        var client = _factory.CreateClient();
        var paused = await StartAndPauseAsync(client);
        var stepId = paused.PendingApprovalStepId!.Value;

        using var start = new ManualResetEventSlim(false);
        var requests = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            return await client.PostAsJsonAsync($"/api/workflows/{paused.Id}/approvals", new { stepId, decision = "Approve" }, ApiClient.Json);
        })).ToList();
        start.Set();
        var responses = await Task.WhenAll(requests);

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Accepted), r =>
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        });

        // The single decision was applied once: the step completed without extra revisions.
        var after = await WaitUntilAsync(client, paused.Id, w => w.PendingApprovalStepId != stepId || w.Status is WorkflowStatus.Completed or WorkflowStatus.Failed);
        var step = after.Steps.Single(s => s.Id == stepId);
        Assert.Equal(AgentStepStatus.Completed, step.Status);
        Assert.Equal(0, step.HumanRevisionCount);

        await CancelIfActiveAsync(client, paused.Id);
    }

    [Fact]
    public async Task Approval_racing_a_cancel_ends_in_one_consistent_terminal_state()
    {
        var client = _factory.CreateClient();
        for (var round = 0; round < 3; round++)
        {
            var paused = await StartAndPauseAsync(client);
            var stepId = paused.PendingApprovalStepId!.Value;

            using var start = new ManualResetEventSlim(false);
            var approve = Task.Run(async () =>
            {
                start.Wait();
                return await client.PostAsJsonAsync($"/api/workflows/{paused.Id}/approvals", new { stepId, decision = "Approve" }, ApiClient.Json);
            });
            var cancel = Task.Run(async () =>
            {
                start.Wait();
                return await client.PostAsJsonAsync($"/api/workflows/{paused.Id}/cancel", new { reason = "race" }, ApiClient.Json);
            });
            start.Set();
            var (approved, cancelled) = (await approve, await cancel);

            Assert.Contains(approved.StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.Conflict });
            Assert.Contains(cancelled.StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.Conflict });
            Assert.True(approved.StatusCode == HttpStatusCode.Accepted || cancelled.StatusCode == HttpStatusCode.Accepted, "One of the two requests must win.");

            var final = await client.WaitForAsync(paused.Id, WorkflowStatus.Cancelled, WorkflowStatus.Completed, WorkflowStatus.Failed);
            Assert.NotEqual(WorkflowStatus.Failed, final.Status);
            if (approved.StatusCode == HttpStatusCode.Conflict)
            {
                // The approval lost because the cancellation closed the checkpoint first.
                Assert.Equal(WorkflowStatus.Cancelled, final.Status);
            }

            // Nothing is left half-way: no paused step and no pending approval on a finished run.
            Assert.Null(final.PendingApprovalStepId);
            Assert.DoesNotContain(final.Steps, s => s.Status is AgentStepStatus.AwaitingApproval or AgentStepStatus.Thinking or AgentStepStatus.Reviewing);
        }
    }

    [Fact]
    public async Task Writes_wait_for_a_locked_database_instead_of_failing()
    {
        var client = _factory.CreateClient();
        await using var blocker = new SqliteConnection($"Data Source={_factory.DatabasePath};Pooling=False");
        await blocker.OpenAsync();
        await using (var begin = blocker.CreateCommand())
        {
            // Takes the database's single write lock, like a long-running writer in another process.
            begin.CommandText = "BEGIN IMMEDIATE;";
            await begin.ExecuteNonQueryAsync();
        }

        var stopwatch = Stopwatch.StartNew();
        var create = client.PostAsJsonAsync("/api/workflows", new { goal = Goal }, ApiClient.Json);
        await Task.Delay(400);
        Assert.False(create.IsCompleted, "The write should be waiting on busy_timeout, not failing with SQLITE_BUSY.");

        await using (var commit = blocker.CreateCommand())
        {
            commit.CommandText = "COMMIT;";
            await commit.ExecuteNonQueryAsync();
        }

        var response = await create;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(400));

        var created = (await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(ApiClient.Json))!;
        await StartAndPauseExistingAsync(client, created.Id);
        await CancelIfActiveAsync(client, created.Id);
    }

    [Fact]
    public async Task Many_parallel_writers_never_surface_sqlite_busy_errors()
    {
        // Its own host: these runs fill the worker slots while they wait for approval.
        using var factory = OrchestratorApiFactory.WithOverrides(new Dictionary<string, string?> { ["Worker:MaxConcurrency"] = "4" });
        var clients = Enumerable.Range(0, 5).Select(i => factory.CreateClientFor($"writer-{i}", "Operator")).ToList();

        var responses = await Task.WhenAll(Enumerable.Range(0, 30).Select(i =>
            clients[i % clients.Count].PostAsJsonAsync("/api/workflows", new { goal = $"{Goal} (#{i})" }, ApiClient.Json)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var page = await clients[0].GetFromJsonAsync<PagedResult<WorkflowSummaryDto>>("/api/workflows?pageSize=100", ApiClient.Json);
        Assert.Equal(30, page!.TotalCount);
        Assert.Equal(5, page.Items.Select(w => w.CreatedBy).Distinct().Count());
    }

    private static async Task<WorkflowDetailDto> StartAndPauseAsync(HttpClient client)
    {
        var created = await client.CreateAsync(new { goal = Goal });
        return await StartAndPauseExistingAsync(client, created.Id);
    }

    private static async Task<WorkflowDetailDto> StartAndPauseExistingAsync(HttpClient client, Guid id)
    {
        var paused = await client.WaitForAsync(id, WorkflowStatus.AwaitingApproval);
        Assert.NotNull(paused.PendingApprovalStepId);
        return paused;
    }

    private static async Task<WorkflowDetailDto> WaitUntilAsync(HttpClient client, Guid id, Func<WorkflowDetailDto, bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var workflow = await client.GetWorkflowAsync(id);
            if (condition(workflow))
            {
                return workflow;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Workflow {id} did not reach the expected state; it is {workflow.Status}.");
            }

            await Task.Delay(25);
        }
    }

    /// <summary>Frees the worker slot held by a paused run so later tests in this fixture are not starved.</summary>
    private static async Task CancelIfActiveAsync(HttpClient client, Guid id)
    {
        var workflow = await client.GetWorkflowAsync(id);
        if (workflow.Status is WorkflowStatus.Completed or WorkflowStatus.Failed or WorkflowStatus.Cancelled)
        {
            return;
        }

        await client.PostAsync($"/api/workflows/{id}/cancel", null);
        await client.WaitForAsync(id, WorkflowStatus.Cancelled, WorkflowStatus.Completed, WorkflowStatus.Failed);
    }
}

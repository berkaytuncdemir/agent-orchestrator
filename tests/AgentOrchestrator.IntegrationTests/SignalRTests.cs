using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using AgentOrchestrator.Domain.Enums;
using Microsoft.AspNetCore.SignalR.Client;

namespace AgentOrchestrator.IntegrationTests;

public sealed class SignalRTests : IClassFixture<OrchestratorApiFactory>
{
    private readonly OrchestratorApiFactory _factory;

    public SignalRTests(OrchestratorApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Hub_streams_typed_events_for_a_subscribed_workflow()
    {
        var events = new ConcurrentQueue<JsonElement>();
        var approvals = Channel.CreateUnbounded<Guid>();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "/hubs/workflows"), o =>
            {
                o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(_factory.IssueToken(OrchestratorApiFactory.DefaultUserId, "Operator"));
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            })
            .Build();

        connection.On<JsonElement>("WorkflowEvent", e =>
        {
            events.Enqueue(e.Clone());
            switch (e.GetProperty("type").GetString())
            {
                case "approval.requested":
                    approvals.Writer.TryWrite(e.GetProperty("stepId").GetGuid());
                    break;
                case "workflow.status_changed" when e.GetProperty("to").GetString() == "Completed":
                    completed.TrySetResult();
                    break;
            }
        });

        await connection.StartAsync();
        await connection.InvokeAsync("SubscribeToAll");

        // The planner gates the data-model task on human approval. The "all" group receives the
        // approval request, which gives the test a deterministic point to join the workflow group
        // before the remaining step, message and telemetry events are produced.
        var client = _factory.CreateClient();
        var created = await client.CreateAsync(new
        {
            goal = "Design the database schema for an e-commerce platform, analyse its security risks and document the API",
            requireApprovalForArchitecture = false,
        });

        var subscribed = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!completed.Task.IsCompleted)
        {
            var next = approvals.Reader.ReadAsync(timeout.Token).AsTask();
            var winner = await Task.WhenAny(next, completed.Task);
            if (winner != next)
            {
                break;
            }

            if (!subscribed)
            {
                await connection.InvokeAsync("SubscribeToWorkflow", created.Id, timeout.Token);
                subscribed = true;
            }

            var response = await client.PostAsJsonAsync($"/api/workflows/{created.Id}/approvals",
                new { stepId = await next, decision = "Approve" }, ApiClient.Json, timeout.Token);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        await completed.Task.WaitAsync(timeout.Token);
        Assert.True(subscribed, "The run never paused for approval.");

        var types = events.Select(e => e.GetProperty("type").GetString()).ToHashSet();
        Assert.Contains("workflow.created", types);
        Assert.Contains("workflow.status_changed", types);
        Assert.Contains("approval.requested", types);
        Assert.Contains("approval.resolved", types);
        Assert.Contains("step.created", types);
        Assert.Contains("step.status_changed", types);
        Assert.Contains("message.recorded", types);
        Assert.Contains("telemetry.token_usage", types);

        // Live messages carry the same structured payload as REST, so the UI can show Critic scores.
        var review = events.First(e => e.GetProperty("type").GetString() == "message.recorded"
            && e.GetProperty("message").GetProperty("type").GetString() == "Review");
        using (var payload = JsonDocument.Parse(review.GetProperty("message").GetProperty("payloadJson").GetString()!))
        {
            Assert.InRange(payload.RootElement.GetProperty("score").GetInt32(), 0, 10);
        }

        var usage = events.Last(e => e.GetProperty("type").GetString() == "telemetry.token_usage");
        Assert.True(usage.GetProperty("runTotal").GetProperty("totalTokens").GetInt32() > 0);
        Assert.Equal(created.Id, usage.GetProperty("workflowRunId").GetGuid());

        var final = await client.GetWorkflowAsync(created.Id);
        Assert.Equal(WorkflowStatus.Completed, final.Status);
    }
}

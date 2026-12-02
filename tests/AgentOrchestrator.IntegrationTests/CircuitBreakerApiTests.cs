using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.IntegrationTests;

public sealed class CircuitBreakerApiTests : IDisposable
{
    private readonly OrchestratorApiFactory _factory = OrchestratorApiFactory.WithOverrides(new Dictionary<string, string?>
    {
        ["Llm:Mock:StubbornTaskRate"] = "1",
        ["Orchestrator:MaxRevisions"] = "2",
    });

    [Fact]
    public async Task Stubborn_critic_trips_the_breaker_and_the_run_still_completes()
    {
        var client = _factory.CreateClient();
        var created = await client.CreateAsync(new { goal = "Analyse the security risks of a public REST API", requireApprovalForArchitecture = false });

        var workflow = await client.WaitForAsync(created.Id, WorkflowStatus.Completed, WorkflowStatus.Failed);

        Assert.Equal(WorkflowStatus.Completed, workflow.Status);
        var tasks = workflow.Steps.Where(s => s.Kind == AgentStepKind.Task).ToList();
        Assert.NotEmpty(tasks);
        Assert.All(tasks, t =>
        {
            Assert.True(t.CircuitBreakerTripped);
            Assert.Equal(2, t.RevisionCount);
            Assert.Equal(3, t.AttemptCount);
        });
    }

    public void Dispose() => _factory.Dispose();
}

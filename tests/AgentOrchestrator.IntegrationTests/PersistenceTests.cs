using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Application.Workflows;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.ValueObjects;
using AgentOrchestrator.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentOrchestrator.IntegrationTests;

public sealed class PersistenceTests : IClassFixture<OrchestratorApiFactory>
{
    private readonly OrchestratorApiFactory _factory;

    public PersistenceTests(OrchestratorApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Aggregate_round_trips_through_sqlite()
    {
        _ = _factory.Server;
        var now = DateTime.UtcNow;
        var run = WorkflowRun.Create(Guid.NewGuid(), "Persist this workflow with its graph intact.", LlmProviderKind.Mock, "mock-sim-1",
            new ExecutionPolicy(2, true, CircuitBreakerAction.EscalateToHuman, 1), now);
        var planning = run.BeginPlanning(now);
        var tasks = run.AcceptPlan(planning.Id, new[]
        {
            new PlannedTask("t1", AgentRole.Researcher, "Research", "Do research", Array.Empty<string>(), false),
            new PlannedTask("t2", AgentRole.Architect, "Design", "Do design", new[] { "t1" }, false),
        }, "plan", "{}", now);
        run.RecordUsage(planning.Id, "mock-sim-1", new TokenUsage(1234, 567, 0.001234m), 1500, now);
        run.RecordMessage(planning.Id, AgentRole.Orchestrator, AgentRole.Researcher, MessageType.Handoff, "go", now);

        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.WorkflowRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var loaded = await context.WorkflowRuns.Include(r => r.Steps).Include(r => r.Messages).AsSplitQuery().SingleAsync(r => r.Id == run.Id);

            Assert.Equal(WorkflowStatus.Running, loaded.Status);
            Assert.Equal(CircuitBreakerAction.EscalateToHuman, loaded.Policy.CircuitBreakerAction);
            Assert.Equal(0.001234m, loaded.TotalUsage.EstimatedCostUsd);
            Assert.Equal(1801, loaded.TotalUsage.TotalTokens);
            Assert.Equal(DateTimeKind.Utc, loaded.CreatedAtUtc.Kind);
            Assert.Equal(new[] { tasks[0].Id }, loaded.GetStep(tasks[1].Id).DependsOn);
            Assert.True(loaded.GetStep(tasks[1].Id).RequiresHumanApproval);
            Assert.Single(loaded.Messages);
            Assert.Equal(new[] { "t1", "t2" }, loaded.GetExecutionOrder().Select(s => s.TaskKey));
        }
    }

    [Fact]
    public async Task Interrupted_runs_are_failed_on_recovery()
    {
        _ = _factory.Server;
        var now = DateTime.UtcNow;
        var run = WorkflowRun.Create(Guid.NewGuid(), "A run that was executing when the server stopped.", LlmProviderKind.Mock, "mock-sim-1", ExecutionPolicy.Default, now);
        run.BeginPlanning(now);

        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.WorkflowRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IWorkflowService>().RecoverInterruptedAsync(CancellationToken.None);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var detail = await scope.ServiceProvider.GetRequiredService<IWorkflowService>().GetAsync(run.Id, CancellationToken.None);
            Assert.Equal(WorkflowStatus.Failed, detail.Status);
            Assert.All(detail.Steps, s => Assert.True(s.Status is AgentStepStatus.Failed or AgentStepStatus.Skipped));
        }
    }

    [Fact]
    public async Task Concurrent_writers_are_detected_with_the_version_token()
    {
        _ = _factory.Server;
        var now = DateTime.UtcNow;
        var run = WorkflowRun.Create(Guid.NewGuid(), "Two writers race to modify this workflow.", LlmProviderKind.Mock, "mock-sim-1", ExecutionPolicy.Default, now);
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.WorkflowRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using var first = _factory.Services.CreateScope();
        using var second = _factory.Services.CreateScope();
        var a = await first.ServiceProvider.GetRequiredService<AppDbContext>().WorkflowRuns.SingleAsync(r => r.Id == run.Id);
        var b = await second.ServiceProvider.GetRequiredService<AppDbContext>().WorkflowRuns.SingleAsync(r => r.Id == run.Id);

        a.Cancel("first", now);
        await first.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        b.Fail("second", now);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync());
    }

    [Fact]
    public async Task Unit_of_work_reports_concurrent_writers_as_an_application_conflict()
    {
        _ = _factory.Server;
        var now = DateTime.UtcNow;
        var run = WorkflowRun.Create(Guid.NewGuid(), "Two writers race through the unit of work.", LlmProviderKind.Mock, "mock-sim-1", ExecutionPolicy.Default, now, "owner-1");
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.WorkflowRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using var first = _factory.Services.CreateScope();
        using var second = _factory.Services.CreateScope();
        var a = await first.ServiceProvider.GetRequiredService<AppDbContext>().WorkflowRuns.SingleAsync(r => r.Id == run.Id);
        var b = await second.ServiceProvider.GetRequiredService<AppDbContext>().WorkflowRuns.SingleAsync(r => r.Id == run.Id);
        Assert.Equal("owner-1", b.CreatedBy);

        a.Cancel("first", now);
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);

        // The application layer sees its own exception type (mapped to 409), never EF Core's.
        b.Fail("second", now);
        var conflict = await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None));
        Assert.IsType<DbUpdateConcurrencyException>(conflict.InnerException);

        using var verify = _factory.Services.CreateScope();
        var stored = await verify.ServiceProvider.GetRequiredService<AppDbContext>().WorkflowRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id);
        Assert.Equal(WorkflowStatus.Cancelled, stored.Status);
    }
}

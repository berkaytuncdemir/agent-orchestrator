using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Application.Orchestration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Infrastructure.Workers;

public sealed class WorkerOptions
{
    public const string SectionName = "Worker";

    /// <summary>Number of workflows executed in parallel. Each gets its own DI scope and DbContext.</summary>
    public int MaxConcurrency { get; set; } = 2;
}

/// <summary>
/// Background consumer of <see cref="IWorkflowQueue"/>. Runs <see cref="WorkerOptions.MaxConcurrency"/>
/// independent loops; each dequeued workflow is executed in a fresh scope so that EF Core change
/// tracking never crosses workflows.
/// </summary>
public sealed class WorkflowWorker : BackgroundService
{
    private readonly IWorkflowQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly WorkerOptions _options;
    private readonly ILogger<WorkflowWorker> _logger;

    public WorkflowWorker(
        IWorkflowQueue queue,
        IServiceScopeFactory scopeFactory,
        IOptions<WorkerOptions> options,
        ILogger<WorkflowWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _queue = queue;
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var concurrency = Math.Clamp(_options.MaxConcurrency, 1, 32);
        _logger.LogInformation("Workflow worker started with {Concurrency} slot(s)", concurrency);
        var loops = Enumerable.Range(1, concurrency).Select(slot => RunLoopAsync(slot, stoppingToken));
        return Task.WhenAll(loops);
    }

    private async Task RunLoopAsync(int slot, CancellationToken stoppingToken)
    {
        // Leave the synchronous part of StartAsync immediately so host start-up is not blocked.
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            Guid workflowRunId;
            try
            {
                workflowRunId = await _queue.DequeueAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            _logger.LogInformation("Slot {Slot} executing workflow {WorkflowRunId}", slot, workflowRunId);
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var engine = scope.ServiceProvider.GetRequiredService<IWorkflowEngine>();
                await engine.ExecuteAsync(workflowRunId, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // The engine records its own failures; anything reaching here is infrastructure-level.
                _logger.LogError(ex, "Slot {Slot} crashed while executing workflow {WorkflowRunId}", slot, workflowRunId);
            }
        }

        _logger.LogInformation("Slot {Slot} stopped", slot);
    }
}

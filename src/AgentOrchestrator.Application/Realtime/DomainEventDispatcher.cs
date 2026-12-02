using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Domain.Common;
using Microsoft.Extensions.Logging;

namespace AgentOrchestrator.Application.Realtime;

public interface IDomainEventDispatcher
{
    /// <summary>Publishes and clears the aggregate's pending events in the order they were raised.</summary>
    Task DispatchAsync(AggregateRoot aggregate, CancellationToken cancellationToken);
}

/// <summary>
/// Publishes domain events after they were persisted. Publishing is best-effort: a disconnected
/// dashboard must never break a workflow, and clients can re-sync from the REST API.
/// </summary>
public sealed class DomainEventDispatcher : IDomainEventDispatcher
{
    private readonly IWorkflowEventPublisher _publisher;
    private readonly ILogger<DomainEventDispatcher> _logger;

    public DomainEventDispatcher(IWorkflowEventPublisher publisher, ILogger<DomainEventDispatcher> logger)
    {
        _publisher = publisher;
        _logger = logger;
    }

    public async Task DispatchAsync(AggregateRoot aggregate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        var pending = aggregate.DomainEvents.ToArray();
        aggregate.ClearDomainEvents();

        foreach (var domainEvent in pending)
        {
            try
            {
                await _publisher.PublishAsync(WorkflowEventMapper.Map(domainEvent), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish {EventType} for workflow {WorkflowRunId}", domainEvent.GetType().Name, domainEvent.WorkflowRunId);
            }
        }
    }
}

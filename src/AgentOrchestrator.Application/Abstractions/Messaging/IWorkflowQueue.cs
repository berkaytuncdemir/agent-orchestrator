namespace AgentOrchestrator.Application.Abstractions.Messaging;

/// <summary>
/// Asynchronous hand-off between the API and background workers
/// (backed by <c>System.Threading.Channels</c> in the Infrastructure layer).
/// </summary>
public interface IWorkflowQueue
{
    ValueTask EnqueueAsync(Guid workflowRunId, CancellationToken cancellationToken);

    ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken);

    /// <summary>Approximate number of queued workflows.</summary>
    int Count { get; }
}

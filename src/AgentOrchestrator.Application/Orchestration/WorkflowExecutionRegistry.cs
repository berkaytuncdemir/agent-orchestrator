using System.Collections.Concurrent;

namespace AgentOrchestrator.Application.Orchestration;

/// <summary>A running execution; disposing it unregisters the workflow.</summary>
public interface IExecutionLease : IDisposable
{
    CancellationToken Token { get; }

    /// <summary>Why the execution was cancelled, when it was cancelled through the registry.</summary>
    string? CancellationReason { get; }
}

/// <summary>Tracks workflows executing in this process so they can be cancelled from the API.</summary>
public interface IWorkflowExecutionRegistry
{
    IExecutionLease Register(Guid workflowRunId, CancellationToken hostToken);

    bool TryCancel(Guid workflowRunId, string reason);

    bool IsRunning(Guid workflowRunId);

    IReadOnlyCollection<Guid> RunningWorkflowIds { get; }
}

public sealed class WorkflowExecutionRegistry : IWorkflowExecutionRegistry
{
    private readonly ConcurrentDictionary<Guid, Lease> _running = new();

    public IReadOnlyCollection<Guid> RunningWorkflowIds => _running.Keys.ToArray();

    public IExecutionLease Register(Guid workflowRunId, CancellationToken hostToken)
    {
        var lease = new Lease(this, workflowRunId, hostToken);
        if (!_running.TryAdd(workflowRunId, lease))
        {
            lease.DisposeSource();
            throw new InvalidOperationException($"Workflow '{workflowRunId}' is already executing.");
        }

        return lease;
    }

    public bool TryCancel(Guid workflowRunId, string reason)
    {
        if (!_running.TryGetValue(workflowRunId, out var lease))
        {
            return false;
        }

        lease.Cancel(reason);
        return true;
    }

    public bool IsRunning(Guid workflowRunId) => _running.ContainsKey(workflowRunId);

    private sealed class Lease : IExecutionLease
    {
        private readonly WorkflowExecutionRegistry _owner;
        private readonly Guid _workflowRunId;
        private readonly CancellationTokenSource _source;
        private string? _reason;
        private int _disposed;

        public Lease(WorkflowExecutionRegistry owner, Guid workflowRunId, CancellationToken hostToken)
        {
            _owner = owner;
            _workflowRunId = workflowRunId;
            _source = CancellationTokenSource.CreateLinkedTokenSource(hostToken);
        }

        public CancellationToken Token => _source.Token;

        public string? CancellationReason => Volatile.Read(ref _reason);

        public void Cancel(string reason)
        {
            Interlocked.CompareExchange(ref _reason, reason, null);
            try
            {
                _source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Execution finished concurrently; nothing left to cancel.
            }
        }

        public void DisposeSource() => _source.Dispose();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner._running.TryRemove(new KeyValuePair<Guid, Lease>(_workflowRunId, this));
                _source.Dispose();
            }
        }
    }
}

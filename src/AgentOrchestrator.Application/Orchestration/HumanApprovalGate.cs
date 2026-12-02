using System.Collections.Concurrent;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Orchestration;

public sealed record HumanApprovalDecision(HumanDecision Decision, string? Feedback, bool TimedOut = false);

/// <summary>An open approval checkpoint. Dispose it once the decision has been handled.</summary>
public interface IApprovalTicket : IDisposable
{
    Guid WorkflowRunId { get; }

    Guid StepId { get; }

    /// <summary>Waits for a human decision. Returns an Abort decision flagged <c>TimedOut</c> when the timeout elapses.</summary>
    Task<HumanApprovalDecision> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// Rendezvous point between the engine (which pauses at a checkpoint) and the API (which
/// delivers the human decision). Tickets are opened <em>before</em> the paused state is
/// published, so a fast reviewer can never answer a checkpoint that is not listening yet.
/// </summary>
public interface IHumanApprovalGate
{
    IApprovalTicket Open(Guid workflowRunId, Guid stepId);

    /// <summary>Delivers a decision. Returns false when no checkpoint is open for that step.</summary>
    bool TrySubmit(Guid workflowRunId, Guid stepId, HumanApprovalDecision decision);

    bool IsWaiting(Guid workflowRunId, Guid stepId);
}

public sealed class HumanApprovalGate : IHumanApprovalGate
{
    private readonly ConcurrentDictionary<(Guid RunId, Guid StepId), TaskCompletionSource<HumanApprovalDecision>> _pending = new();
    private readonly TimeProvider _timeProvider;

    public HumanApprovalGate(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public IApprovalTicket Open(Guid workflowRunId, Guid stepId)
    {
        var source = new TaskCompletionSource<HumanApprovalDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd((workflowRunId, stepId), source))
        {
            throw new InvalidOperationException($"An approval checkpoint is already open for step '{stepId}'.");
        }

        return new Ticket(this, workflowRunId, stepId, source);
    }

    public bool TrySubmit(Guid workflowRunId, Guid stepId, HumanApprovalDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return _pending.TryGetValue((workflowRunId, stepId), out var source) && source.TrySetResult(decision);
    }

    public bool IsWaiting(Guid workflowRunId, Guid stepId) =>
        _pending.TryGetValue((workflowRunId, stepId), out var source) && !source.Task.IsCompleted;

    private void Close(Guid workflowRunId, Guid stepId, TaskCompletionSource<HumanApprovalDecision> source)
    {
        source.TrySetCanceled();
        _pending.TryRemove(new KeyValuePair<(Guid, Guid), TaskCompletionSource<HumanApprovalDecision>>((workflowRunId, stepId), source));
    }

    private sealed class Ticket : IApprovalTicket
    {
        private readonly HumanApprovalGate _gate;
        private readonly TaskCompletionSource<HumanApprovalDecision> _source;
        private int _disposed;

        public Ticket(HumanApprovalGate gate, Guid workflowRunId, Guid stepId, TaskCompletionSource<HumanApprovalDecision> source)
        {
            _gate = gate;
            WorkflowRunId = workflowRunId;
            StepId = stepId;
            _source = source;
        }

        public Guid WorkflowRunId { get; }

        public Guid StepId { get; }

        public async Task<HumanApprovalDecision> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
            try
            {
                return await _source.Task.WaitAsync(timeout, _gate._timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return new HumanApprovalDecision(HumanDecision.Abort, $"No decision within {timeout:g}.", TimedOut: true);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _gate.Close(WorkflowRunId, StepId, _source);
            }
        }
    }
}

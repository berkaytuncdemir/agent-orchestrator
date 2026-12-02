using System.Collections.Concurrent;
using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Application.Realtime;

namespace AgentOrchestrator.UnitTests.Fakes;

public sealed class RecordingEventPublisher : IWorkflowEventPublisher
{
    private readonly ConcurrentQueue<WorkflowEvent> _events = new();
    private readonly List<(Func<WorkflowEvent, bool> Predicate, TaskCompletionSource<WorkflowEvent> Source)> _waiters = new();
    private readonly object _gate = new();

    public IReadOnlyList<WorkflowEvent> Events => _events.ToArray();

    public Task PublishAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken)
    {
        _events.Enqueue(workflowEvent);
        lock (_gate)
        {
            foreach (var waiter in _waiters.Where(w => w.Predicate(workflowEvent)).ToList())
            {
                waiter.Source.TrySetResult(workflowEvent);
                _waiters.Remove(waiter);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Waits for the next event of type <typeparamref name="T"/> published after this call.</summary>
    public async Task<T> WaitForAsync<T>(TimeSpan timeout)
        where T : WorkflowEvent
    {
        var source = new TaskCompletionSource<WorkflowEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _waiters.Add((e => e is T, source));
        }

        return (T)await source.Task.WaitAsync(timeout);
    }
}

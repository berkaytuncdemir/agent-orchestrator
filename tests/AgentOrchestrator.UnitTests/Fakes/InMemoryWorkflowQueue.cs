using System.Threading.Channels;
using AgentOrchestrator.Application.Abstractions.Messaging;

namespace AgentOrchestrator.UnitTests.Fakes;

public sealed class InMemoryWorkflowQueue : IWorkflowQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();

    public int Count => _channel.Reader.Count;

    public ValueTask EnqueueAsync(Guid workflowRunId, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(workflowRunId, cancellationToken);

    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);
}

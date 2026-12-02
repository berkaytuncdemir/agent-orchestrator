using System.Threading.Channels;
using AgentOrchestrator.Application.Abstractions.Messaging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Infrastructure.Queue;

public sealed class QueueOptions
{
    public const string SectionName = "Queue";

    /// <summary>Maximum queued workflows; producers wait when the queue is full (back-pressure).</summary>
    public int Capacity { get; set; } = 100;
}

/// <summary>In-process, bounded work queue built on <see cref="Channel{T}"/>.</summary>
public sealed class ChannelWorkflowQueue : IWorkflowQueue
{
    private readonly Channel<Guid> _channel;

    public ChannelWorkflowQueue(IOptions<QueueOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var capacity = options.Value.Capacity;
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), capacity, "Queue capacity must be at least 1.");
        }

        _channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });
    }

    public int Count => _channel.Reader.Count;

    public ValueTask EnqueueAsync(Guid workflowRunId, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(workflowRunId, cancellationToken);

    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);
}

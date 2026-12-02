namespace AgentOrchestrator.Domain.Common;

/// <summary>
/// Marker base class for aggregate roots. Only aggregate roots are loaded and saved
/// through repositories; child entities are modified exclusively through their root.
/// </summary>
public abstract class AggregateRoot : Entity
{
    protected AggregateRoot(Guid id)
        : base(id)
    {
    }

    protected AggregateRoot()
    {
    }

    /// <summary>
    /// Optimistic concurrency token, incremented on every state change of the aggregate.
    /// </summary>
    public long Version { get; private set; }

    protected void Touch() => Version++;
}

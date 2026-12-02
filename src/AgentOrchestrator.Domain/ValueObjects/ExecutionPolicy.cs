using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.Exceptions;

namespace AgentOrchestrator.Domain.ValueObjects;

/// <summary>
/// Per-workflow execution rules: revision budget (circuit breaker), human approval rules
/// and what to do when the breaker trips. Snapshotted on the run so that changing global
/// configuration never alters a workflow that is already in flight.
/// </summary>
public sealed record ExecutionPolicy
{
    public const int AbsoluteMaxRevisions = 10;
    public const int AbsoluteMaxHumanRevisions = 10;

    public static readonly ExecutionPolicy Default = new(3, true, CircuitBreakerAction.AcceptLastOutput, 3);

    public ExecutionPolicy(
        int maxRevisions,
        bool requireApprovalForArchitecture,
        CircuitBreakerAction circuitBreakerAction,
        int maxHumanRevisions)
    {
        if (maxRevisions < 0 || maxRevisions > AbsoluteMaxRevisions)
        {
            throw new DomainException($"Max revisions must be between 0 and {AbsoluteMaxRevisions}.");
        }

        if (maxHumanRevisions < 0 || maxHumanRevisions > AbsoluteMaxHumanRevisions)
        {
            throw new DomainException($"Max human revisions must be between 0 and {AbsoluteMaxHumanRevisions}.");
        }

        if (!Enum.IsDefined(circuitBreakerAction))
        {
            throw new DomainException($"Unknown circuit breaker action '{circuitBreakerAction}'.");
        }

        MaxRevisions = maxRevisions;
        RequireApprovalForArchitecture = requireApprovalForArchitecture;
        CircuitBreakerAction = circuitBreakerAction;
        MaxHumanRevisions = maxHumanRevisions;
    }

    /// <summary>Maximum critic-requested revisions per task before the circuit breaker trips.</summary>
    public int MaxRevisions { get; }

    /// <summary>When true every Architect task pauses for human approval.</summary>
    public bool RequireApprovalForArchitecture { get; }

    public CircuitBreakerAction CircuitBreakerAction { get; }

    /// <summary>Maximum human-requested revisions per task (protects against endless loops too).</summary>
    public int MaxHumanRevisions { get; }
}

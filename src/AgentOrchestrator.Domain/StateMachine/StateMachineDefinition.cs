using System.Collections.Frozen;
using AgentOrchestrator.Domain.Exceptions;

namespace AgentOrchestrator.Domain.StateMachine;

/// <summary>
/// Immutable, thread-safe state machine definition. State lives on the entity; the definition
/// only validates and resolves transitions, so one instance is shared by every entity.
/// </summary>
public sealed class StateMachineDefinition<TState, TTrigger, TContext>
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    private readonly FrozenDictionary<TState, FrozenDictionary<TTrigger, Transition<TState, TTrigger, TContext>>> _table;
    private readonly FrozenSet<TState> _terminalStates;

    internal StateMachineDefinition(
        string name,
        IEnumerable<Transition<TState, TTrigger, TContext>> transitions,
        IEnumerable<TState> terminalStates)
    {
        Name = name;
        var list = transitions.ToList();
        Transitions = list.AsReadOnly();
        _table = list
            .GroupBy(t => t.From)
            .ToFrozenDictionary(g => g.Key, g => g.ToFrozenDictionary(t => t.Trigger));
        _terminalStates = terminalStates.ToFrozenSet();
    }

    public string Name { get; }

    /// <summary>Every transition, useful for documentation and for rendering the machine in the UI.</summary>
    public IReadOnlyList<Transition<TState, TTrigger, TContext>> Transitions { get; }

    public IReadOnlyCollection<TState> TerminalStates => _terminalStates;

    public bool IsTerminal(TState state) => _terminalStates.Contains(state);

    public bool CanFire(TState current, TTrigger trigger, TContext context) =>
        TryResolve(current, trigger, context, out _, out _);

    public IReadOnlyList<TTrigger> GetPermittedTriggers(TState current, TContext context)
    {
        if (!_table.TryGetValue(current, out var byTrigger))
        {
            return Array.Empty<TTrigger>();
        }

        return byTrigger.Values
            .Where(t => t.Guard is null || t.Guard(context))
            .Select(t => t.Trigger)
            .OrderBy(t => t)
            .ToArray();
    }

    /// <summary>Resolves the destination state or throws <see cref="InvalidStateTransitionException"/>.</summary>
    public TState Fire(TState current, TTrigger trigger, TContext context)
    {
        if (TryResolve(current, trigger, context, out var destination, out var failureReason))
        {
            return destination;
        }

        throw new InvalidStateTransitionException(Name, current.ToString(), trigger.ToString(), failureReason);
    }

    private bool TryResolve(TState current, TTrigger trigger, TContext context, out TState destination, out string? failureReason)
    {
        destination = current;
        failureReason = null;

        if (_terminalStates.Contains(current))
        {
            failureReason = "state is terminal";
            return false;
        }

        if (!_table.TryGetValue(current, out var byTrigger) || !byTrigger.TryGetValue(trigger, out var transition))
        {
            return false;
        }

        if (transition.Guard is not null && !transition.Guard(context))
        {
            failureReason = $"guard failed ({transition.GuardDescription ?? "unnamed guard"})";
            return false;
        }

        destination = transition.To;
        return true;
    }
}

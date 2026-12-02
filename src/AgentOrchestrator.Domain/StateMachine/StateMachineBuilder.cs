namespace AgentOrchestrator.Domain.StateMachine;

/// <summary>
/// Fluent builder for <see cref="StateMachineDefinition{TState,TTrigger,TContext}"/>.
/// <code>
/// builder.Configure(Idle).Permit(Start, Thinking).PermitIf(Retry, Thinking, ctx =&gt; ctx.CanRetry, "retry budget left");
/// </code>
/// </summary>
public sealed class StateMachineBuilder<TState, TTrigger, TContext>
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    private readonly string _name;
    private readonly List<Transition<TState, TTrigger, TContext>> _transitions = new();
    private readonly HashSet<TState> _terminal = new();

    public StateMachineBuilder(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = name;
    }

    public StateConfiguration Configure(TState state) => new(this, state);

    public StateMachineBuilder<TState, TTrigger, TContext> Terminal(params TState[] states)
    {
        foreach (var state in states)
        {
            _terminal.Add(state);
        }

        return this;
    }

    public StateMachineDefinition<TState, TTrigger, TContext> Build()
    {
        var duplicates = _transitions
            .GroupBy(t => (t.From, t.Trigger))
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.From}+{g.Key.Trigger}")
            .ToList();

        if (duplicates.Count > 0)
        {
            throw new InvalidOperationException(
                $"State machine '{_name}' has ambiguous transitions: {string.Join(", ", duplicates)}.");
        }

        var leavingTerminal = _transitions.Where(t => _terminal.Contains(t.From)).ToList();
        if (leavingTerminal.Count > 0)
        {
            throw new InvalidOperationException(
                $"State machine '{_name}' declares transitions out of terminal states: " +
                string.Join(", ", leavingTerminal.Select(t => $"{t.From}+{t.Trigger}")) + ".");
        }

        return new StateMachineDefinition<TState, TTrigger, TContext>(_name, _transitions, _terminal);
    }

    public sealed class StateConfiguration
    {
        private readonly StateMachineBuilder<TState, TTrigger, TContext> _owner;
        private readonly TState _state;

        internal StateConfiguration(StateMachineBuilder<TState, TTrigger, TContext> owner, TState state)
        {
            _owner = owner;
            _state = state;
        }

        public StateConfiguration Permit(TTrigger trigger, TState destination)
        {
            _owner._transitions.Add(new Transition<TState, TTrigger, TContext>(_state, trigger, destination, null, null));
            return this;
        }

        public StateConfiguration PermitIf(TTrigger trigger, TState destination, Func<TContext, bool> guard, string guardDescription)
        {
            ArgumentNullException.ThrowIfNull(guard);
            _owner._transitions.Add(new Transition<TState, TTrigger, TContext>(_state, trigger, destination, guard, guardDescription));
            return this;
        }

        public StateConfiguration Configure(TState state) => _owner.Configure(state);

        public StateMachineBuilder<TState, TTrigger, TContext> Terminal(params TState[] states) => _owner.Terminal(states);
    }
}

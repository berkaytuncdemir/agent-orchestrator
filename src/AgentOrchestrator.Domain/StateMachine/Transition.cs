namespace AgentOrchestrator.Domain.StateMachine;

/// <summary>A single edge of a state machine, optionally protected by a guard.</summary>
public sealed record Transition<TState, TTrigger, TContext>(
    TState From,
    TTrigger Trigger,
    TState To,
    Func<TContext, bool>? Guard,
    string? GuardDescription)
    where TState : struct, Enum
    where TTrigger : struct, Enum;

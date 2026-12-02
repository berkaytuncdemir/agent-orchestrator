namespace AgentOrchestrator.Domain.Exceptions;

/// <summary>Raised when a trigger is fired that the current state does not permit.</summary>
public sealed class InvalidStateTransitionException : DomainException
{
    public InvalidStateTransitionException(string machine, string state, string trigger, string? reason = null)
        : base(BuildMessage(machine, state, trigger, reason))
    {
        Machine = machine;
        State = state;
        Trigger = trigger;
    }

    public string Machine { get; }

    public string State { get; }

    public string Trigger { get; }

    private static string BuildMessage(string machine, string state, string trigger, string? reason) =>
        reason is null
            ? $"[{machine}] Trigger '{trigger}' is not permitted in state '{state}'."
            : $"[{machine}] Trigger '{trigger}' is not permitted in state '{state}': {reason}";
}

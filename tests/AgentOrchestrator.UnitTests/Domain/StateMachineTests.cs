using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.Exceptions;
using AgentOrchestrator.Domain.StateMachine;

namespace AgentOrchestrator.UnitTests.Domain;

public class StateMachineTests
{
    private enum Light { Red, Green, Off }

    private enum Signal { Go, Stop, PowerOff }

    private sealed record Ctx(bool Powered);

    private static StateMachineDefinition<Light, Signal, Ctx> BuildLight() =>
        new StateMachineBuilder<Light, Signal, Ctx>("Light")
            .Configure(Light.Red).PermitIf(Signal.Go, Light.Green, c => c.Powered, "powered").Permit(Signal.PowerOff, Light.Off)
            .Configure(Light.Green).Permit(Signal.Stop, Light.Red).Permit(Signal.PowerOff, Light.Off)
            .Terminal(Light.Off)
            .Build();

    [Fact]
    public void Fire_follows_permitted_transitions()
    {
        var machine = BuildLight();
        Assert.Equal(Light.Green, machine.Fire(Light.Red, Signal.Go, new Ctx(true)));
        Assert.Equal(Light.Red, machine.Fire(Light.Green, Signal.Stop, new Ctx(true)));
    }

    [Fact]
    public void Failed_guard_reports_its_description()
    {
        var machine = BuildLight();
        var ex = Assert.Throws<InvalidStateTransitionException>(() => machine.Fire(Light.Red, Signal.Go, new Ctx(false)));
        Assert.Contains("powered", ex.Message, StringComparison.Ordinal);
        Assert.False(machine.CanFire(Light.Red, Signal.Go, new Ctx(false)));
    }

    [Fact]
    public void Terminal_states_accept_no_triggers()
    {
        var machine = BuildLight();
        Assert.True(machine.IsTerminal(Light.Off));
        Assert.Empty(machine.GetPermittedTriggers(Light.Off, new Ctx(true)));
        Assert.Throws<InvalidStateTransitionException>(() => machine.Fire(Light.Off, Signal.Go, new Ctx(true)));
    }

    [Fact]
    public void Builder_rejects_ambiguous_transitions()
    {
        var builder = new StateMachineBuilder<Light, Signal, Ctx>("Bad");
        builder.Configure(Light.Red).Permit(Signal.Go, Light.Green).Permit(Signal.Go, Light.Off);
        Assert.Throws<InvalidOperationException>(builder.Build);
    }

    [Fact]
    public void Builder_rejects_transitions_out_of_terminal_states()
    {
        var builder = new StateMachineBuilder<Light, Signal, Ctx>("Bad");
        builder.Configure(Light.Off).Permit(Signal.Go, Light.Green);
        builder.Terminal(Light.Off);
        Assert.Throws<InvalidOperationException>(builder.Build);
    }

    [Fact]
    public void Built_in_machines_have_expected_terminal_states()
    {
        Assert.Equal(
            new[] { WorkflowStatus.Completed, WorkflowStatus.Failed, WorkflowStatus.Cancelled }.OrderBy(s => s),
            WorkflowStateMachine.Definition.TerminalStates.OrderBy(s => s));
        Assert.Equal(
            new[] { AgentStepStatus.Completed, AgentStepStatus.Failed, AgentStepStatus.Skipped }.OrderBy(s => s),
            AgentStepStateMachine.Definition.TerminalStates.OrderBy(s => s));
    }
}

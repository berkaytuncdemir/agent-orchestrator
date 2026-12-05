# ADR 001: One immutable, generic state machine definition at the domain layer

**Status:** Accepted

## Context

A workflow run and each of its agent steps move through many states. A run goes Pending → Planning → Running ⇄ AwaitingApproval → Synthesizing → Completed, with Failed and Cancelled reachable from any non-terminal state. Steps have their own lifecycle with revision loops.

These transitions are triggered from several places: the background engine, the HTTP API, cancellation, and startup recovery. If every caller assigned `Status` directly, or checked preconditions in its own way, an illegal transition would be possible. Approving a completed run or synthesizing before all tasks finish are examples. The resulting state would be persisted silently.

## Decision

- **A generic definition.** `StateMachineDefinition<TState, TTrigger, TContext>` (in `AgentOrchestrator.Domain/StateMachine`) is built once with `StateMachineBuilder`, using `Configure(state).Permit(trigger, to)` and `PermitIf(trigger, to, guard, description)`.
- **Validated at build time.** `Build()` rejects ambiguous `(state, trigger)` pairs and any transition out of a terminal state, so a broken table fails at startup, not in production.
- **Immutable and shared.** The table is stored in a `FrozenDictionary` and terminal states in a `FrozenSet`. The definition holds no state, so one static instance (`WorkflowStateMachine.Definition`, `AgentStepStateMachine.Definition`) is shared thread-safely by every entity. The state itself lives on the entity.
- **Guards read the aggregate.** Examples are "plan contains at least one task", "a step is waiting for approval" and "every task step is completed". Each guard has a description, so a rejected transition explains itself.
- **One way to change state.** `WorkflowRun.Status` and `AgentStep.Status` have private setters. The only write path is the private `Transition(...)` method, which calls `Definition.Fire(...)`. That method either returns the destination state or throws `InvalidStateTransitionException`, with the machine name, state, trigger and failed guard. Every successful transition also calls `Touch()` (the `AggregateRoot.Version` increment) and raises a `WorkflowStatusChangedDomainEvent`.
- **The UI can read the machine.** `Transitions` and `GetPermittedTriggers(...)` expose the machine to the UI and the tests.

## Consequences

- Illegal transitions are rejected at a single choke point in the domain, with no infrastructure involved, and every state change emits an event. To be precise, they are rejected at *runtime*. The C# type system does not prevent them at compile time.
- The domain project stays dependency-free. `System.Collections.Frozen` is part of the .NET 8 BCL.
- Guards run on the aggregate's current in-memory state. They do not protect against two processes holding different copies of the aggregate. That is handled by the optimistic concurrency token ([ADR 003](003-sqlite-wal-and-signalr-catchup-sync.md)) and by keeping the engine the single owner of a running aggregate ([ADR 002](002-race-free-human-approval-gate.md)).
- Adding a state or trigger means editing one table. The builder's duplicate check catches conflicting edits.

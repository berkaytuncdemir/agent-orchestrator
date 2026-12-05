# ADR 002: Race-free human approval gate

**Status:** Accepted

## Context

A workflow can pause for a human decision on a task step: Approve, Revise with feedback, or Abort. This creates three races:

1. **Lost decision.** If the engine published "awaiting approval" before it started listening, a fast reviewer (or a script) could submit a decision that nobody receives.
2. **Double decision.** Two reviewers, a double-clicked button or a retried HTTP request can submit several decisions for the same checkpoint. Each must not be applied separately.
3. **Two writers.** If the API applied the decision to the `WorkflowRun` aggregate itself while the engine also holds and mutates it, the two writers would conflict or overwrite each other.

## Decision

- **The engine owns the running aggregate.** `WorkflowService.SubmitApprovalAsync` checks ownership and that the run is `AwaitingApproval` for *that* step (otherwise it returns `409`). It then only *hands the decision over* through `IHumanApprovalGate.TrySubmit`. It never mutates or saves the aggregate.
- **Open the ticket before pausing.** In `WorkflowEngine.HumanCheckpointAsync`, the order is:
  1. `using var ticket = _approvalGate.Open(run.Id, stepId)`: start listening
  2. `run.RequestHumanApproval(stepId, now)`: the state machine moves to `AwaitingApproval`
  3. `CommitAsync`: persist, then dispatch domain events, so the UI learns about the pause only after it is durable and a listener exists
  4. `await ticket.WaitAsync(HumanApprovalTimeout, token)`
- **Exactly one decision wins.** `HumanApprovalGate` keeps one `TaskCompletionSource<HumanApprovalDecision>` per `(runId, stepId)` in a `ConcurrentDictionary`, created with `RunContinuationsAsynchronously`. `TrySubmit` succeeds only if `TrySetResult` succeeds, which is atomic, so only the first decision is accepted. Later ones return `false`, and the API answers `409 Conflict` with a problem+json body.
- **A timeout resolves the step.** `WaitAsync` turns a timeout into `Abort` with `TimedOut = true` (default `HumanApprovalTimeout` is 30 minutes). A revise request beyond the step's human-revision budget is treated as approving the last version.
- **Cleanup is idempotent.** Disposing the ticket uses `Interlocked.Exchange` and removes the exact `(key, source)` pair, so a closed checkpoint can never be answered.

## Consequences

- `ConcurrencyTests.Concurrent_approvals_of_the_same_step_are_accepted_exactly_once` sends 8 simultaneous approvals and asserts exactly one `202 Accepted`, seven `409`s, and a step completed with zero extra revisions. A second test races an approval against a cancel and asserts one consistent terminal state.
- Pending checkpoints live **in process memory**. If the server restarts while a run is waiting, the checkpoint is gone. `RecoverInterruptedAsync` marks such runs `Failed` at startup instead of leaving them stuck. There is also no cross-node coordination: this design assumes a single API/engine instance.
- A reviewer who loses the race gets an explicit `409` instead of a silent no-op.

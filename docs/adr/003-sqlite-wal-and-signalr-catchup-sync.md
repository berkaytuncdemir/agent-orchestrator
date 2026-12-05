# ADR 003: SQLite in WAL mode with optimistic concurrency, and SignalR catch-up sync

**Status:** Accepted

## Context

The system should run with one `docker compose up` and no external database. That points to SQLite. But several writers touch the database at once: worker slots (`WorkerOptions.MaxConcurrency`, default 2), API requests and startup recovery. SQLite allows only one writer at a time, so without care, writers fail with `SQLITE_BUSY`.

Separately, the dashboard depends on live SignalR events. Connections drop: the network changes, laptops sleep, the backend restarts. SignalR does not replay events missed while disconnected, and group membership is per connection, so it is lost on reconnect.

## Decision

**Persistence**

- **WAL mode.** `DatabaseInitializer` sets `PRAGMA journal_mode = WAL` at startup, so readers do not block the writer.
- **Per-connection pragmas.** `SqlitePragmaInterceptor` applies `busy_timeout` (from `DatabaseOptions.BusyTimeoutMs`), `foreign_keys = ON` and `synchronous = NORMAL` on every connection open. With `busy_timeout`, writers wait for the lock instead of failing immediately.
- **Retry only what is transient.** `SqliteRetryingExecutionStrategy` retries `SQLITE_BUSY` / `SQLITE_LOCKED` with exponential back-off. This covers contention that waiting cannot fix, such as `SQLITE_BUSY_SNAPSHOT` under WAL.
- **Optimistic concurrency.** `AggregateRoot.Version` is incremented by every aggregate mutation (`Touch()`) and mapped with `IsConcurrencyToken()`. `AppDbContext` translates `DbUpdateConcurrencyException` into a domain-level `ConcurrencyConflictException`. These conflicts are **never retried blindly**. They become a `409` for the caller. In one case, a cancel that races an engine start, the cancellation is handed to the running engine (`_executions.TryCancel`) instead.

**Realtime catch-up** (`web/src/hooks/useWorkflowHub.ts`)

- The connection uses `withAutomaticReconnect` with a retry-forever policy, and initial start failures are retried too.
- On every (re)connect the client re-joins its groups (`SubscribeToWorkflow`, `SubscribeToAll`) and fetches two things over REST: the workflow snapshot and `GET /api/workflows/{id}/messages?afterSequence=<last applied>`.
- Every agent message carries a per-run, monotonically increasing `sequence`. The reducer keeps messages in a `Map` keyed by sequence, so applying the same message twice changes nothing. `lastSequence` is the catch-up cursor.
- Live events that arrive while the snapshot is in flight are buffered and replayed on top of it. Events delivered through both the workflow group and the "all" group are de-duplicated.

## Consequences

- Parallel writers wait or retry instead of erroring. `ConcurrencyTests` covers both a locked database and many parallel writers, and `SqliteResilienceTests` covers the retry strategy.
- The UI converges to the persisted state after any disconnect. A *backend* restart is a different case: runs that were mid-execution are marked `Failed` by startup recovery. The UI reflects that correctly, but the run does not continue.
- SQLite caps throughput at one writer and ties the system to one node. Moving to PostgreSQL would keep the same concurrency-token design, but the pragmas and the busy-retry strategy would be replaced.
- `synchronous = NORMAL` under WAL can lose the last transactions on power loss (not on an application crash). That is acceptable for this workload.

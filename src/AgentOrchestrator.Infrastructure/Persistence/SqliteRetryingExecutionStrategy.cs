using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Storage;

namespace AgentOrchestrator.Infrastructure.Persistence;

/// <summary>
/// Retries operations that failed because the SQLite database was busy or locked.
/// </summary>
/// <remarks>
/// <c>busy_timeout</c> already makes SQLite wait for a lock, but some contention cannot be solved
/// by waiting: a read transaction that tries to upgrade to a write while another connection
/// committed (SQLITE_BUSY_SNAPSHOT under WAL), or a lock held longer than the timeout. Those need
/// the whole operation to be replayed, which is what an EF Core execution strategy does
/// (SaveChanges runs in its own transaction, so a replay is atomic). Optimistic concurrency
/// failures are never retried here; they surface as a 409 so no update is lost.
/// </remarks>
public sealed class SqliteRetryingExecutionStrategy : ExecutionStrategy
{
    /// <summary>SQLITE_BUSY: the database file is locked by another connection.</summary>
    public const int SqliteBusy = 5;

    /// <summary>SQLITE_LOCKED: a table is locked by another statement on a shared cache.</summary>
    public const int SqliteLocked = 6;

    public SqliteRetryingExecutionStrategy(ExecutionStrategyDependencies dependencies, int maxRetryCount, TimeSpan maxRetryDelay)
        : base(dependencies, maxRetryCount, maxRetryDelay)
    {
    }

    /// <summary>Whether an exception is a transient lock conflict worth replaying.</summary>
    public static bool IsTransient(Exception? exception) =>
        exception is SqliteException { SqliteErrorCode: SqliteBusy or SqliteLocked };

    protected override bool ShouldRetryOn(Exception exception) => IsTransient(exception);
}

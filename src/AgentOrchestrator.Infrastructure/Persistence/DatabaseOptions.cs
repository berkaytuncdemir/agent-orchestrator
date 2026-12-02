namespace AgentOrchestrator.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending EF Core migrations on start-up (creates the database when missing).</summary>
    public bool MigrateOnStartup { get; set; } = true;

    /// <summary>Re-queue pending runs and fail interrupted runs on start-up.</summary>
    public bool RecoverOnStartup { get; set; } = true;

    /// <summary>
    /// How long SQLite waits on a locked database before returning SQLITE_BUSY
    /// (<c>PRAGMA busy_timeout</c>, set on every opened connection).
    /// </summary>
    public int BusyTimeoutMs { get; set; } = 5_000;

    /// <summary>
    /// Retries of a whole operation (for example SaveChanges) that still failed with
    /// SQLITE_BUSY/SQLITE_LOCKED, with exponential back-off and jitter.
    /// </summary>
    public int MaxRetryCount { get; set; } = 6;

    /// <summary>Upper bound for a single back-off delay between retries.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Switch the database to write-ahead logging so readers never block the writer and the
    /// writer never blocks readers.
    /// </summary>
    public bool UseWriteAheadLog { get; set; } = true;
}

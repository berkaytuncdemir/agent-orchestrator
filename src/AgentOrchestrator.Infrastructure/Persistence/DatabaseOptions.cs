namespace AgentOrchestrator.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending EF Core migrations on start-up (creates the database when missing).</summary>
    public bool MigrateOnStartup { get; set; } = true;

    /// <summary>Re-queue pending runs and fail interrupted runs on start-up.</summary>
    public bool RecoverOnStartup { get; set; } = true;
}

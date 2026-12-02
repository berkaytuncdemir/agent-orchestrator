using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace AgentOrchestrator.IntegrationTests;

/// <summary>
/// Hosts the real API (EF Core + SQLite file, Channel queue, background worker, SignalR) with an
/// instant, deterministic simulation provider. Each factory gets its own database file.
/// </summary>
public sealed class OrchestratorApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"orchestrator-tests-{Guid.NewGuid():N}.db");
    private readonly Dictionary<string, string?> _overrides;

    public OrchestratorApiFactory()
        : this(new Dictionary<string, string?>())
    {
    }

    private OrchestratorApiFactory(IDictionary<string, string?> overrides)
    {

        _overrides = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Orchestrator"] = $"Data Source={_databasePath}",
            ["Llm:Mock:LatencyMultiplier"] = "0",
            ["Llm:Mock:CriticRejectionRate"] = "0",
            ["Llm:Mock:StubbornTaskRate"] = "0",
            ["Llm:Mock:MalformedResponseRate"] = "0",
            ["Llm:OpenAI:ApiKey"] = string.Empty,
            ["Llm:Anthropic:ApiKey"] = string.Empty,
            ["Orchestrator:HumanApprovalTimeout"] = "00:01:00",
        };

        foreach (var (key, value) in overrides)
        {
            _overrides[key] = value;
        }
    }

    public string DatabasePath => _databasePath;

    /// <summary>Creates a factory whose configuration is layered with the given overrides.</summary>
    public static OrchestratorApiFactory WithOverrides(IDictionary<string, string?> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        return new OrchestratorApiFactory(overrides);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(_overrides));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _databasePath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}

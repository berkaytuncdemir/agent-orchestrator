using System.Net.Http.Headers;
using AgentOrchestrator.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgentOrchestrator.IntegrationTests;

/// <summary>
/// Hosts the real API (EF Core + SQLite file, Channel queue, background worker, SignalR) with an
/// instant, deterministic simulation provider. Each factory gets its own database file.
/// Clients from <see cref="WebApplicationFactory{TEntryPoint}.CreateClient()"/> are signed in as
/// <see cref="DefaultUserId"/> (Operator); use the helpers below for other callers.
/// </summary>
public sealed class OrchestratorApiFactory : WebApplicationFactory<Program>
{
    public const string DefaultUserId = "test-operator";
    public const string TestSigningKey = "integration-tests-signing-key-0123456789-abcdefghijklmnop";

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
            ["Auth:Jwt:SigningKey"] = TestSigningKey,
            ["Auth:DemoTokens:Enabled"] = "true",
            ["RateLimiting:ApiPermitsPerMinute"] = "100000",
            ["RateLimiting:WorkflowCreatesPerMinute"] = "100000",
            ["RateLimiting:AuthPermitsPerMinute"] = "100000",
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

    /// <summary>Issues a valid access token for any user and role.</summary>
    public string IssueToken(string userId, string role) =>
        Services.GetRequiredService<IAccessTokenIssuer>().Issue(userId, userId, role, "jwt").Token;

    /// <summary>A client signed in as <paramref name="userId"/> with <paramref name="role"/>.</summary>
    public HttpClient CreateClientFor(string userId, string role)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(userId, role));
        return client;
    }

    /// <summary>A client without credentials.</summary>
    public HttpClient CreateAnonymousClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = null;
        return client;
    }

    protected override void ConfigureClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(DefaultUserId, AppRoles.Operator));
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

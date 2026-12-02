using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Enums;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AgentOrchestrator.IntegrationTests;

/// <summary>Authentication (JWT, API key, demo tokens), role-based authorization, ownership and rate limits.</summary>
public sealed class SecurityTests : IClassFixture<OrchestratorApiFactory>
{
    private const string Goal = "Design the database schema for an e-commerce platform, analyse its security risks and document the API";
    private readonly OrchestratorApiFactory _factory;

    public SecurityTests(OrchestratorApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("GET", "/api/workflows")]
    [InlineData("POST", "/api/workflows")]
    [InlineData("GET", "/api/providers")]
    [InlineData("PUT", "/api/providers/OpenAI/api-key")]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("POST", "/hubs/workflows/negotiate?negotiateVersion=1")]
    public async Task Anonymous_callers_are_rejected_with_401_problem_details(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PUT")
        {
            request.Content = JsonContent.Create(new { goal = Goal, apiKey = "sk-test-0123456789abcdefghij" });
        }

        var response = await _factory.CreateAnonymousClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Public_endpoints_stay_reachable_without_a_token()
    {
        var anonymous = _factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health")).StatusCode);
        var config = await anonymous.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.True(config.GetProperty("demoTokensEnabled").GetBoolean());
        Assert.Equal(new[] { "Admin", "Operator" }, config.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ToArray());
    }

    [Fact]
    public async Task Tokens_with_a_foreign_signature_or_in_the_past_are_rejected()
    {
        var handler = new JsonWebTokenHandler();
        string Token(string key, DateTime expires) => handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "agent-orchestrator",
            Audience = "agent-orchestrator",
            NotBefore = expires.AddHours(-2),
            IssuedAt = expires.AddHours(-2),
            Expires = expires,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object> { ["sub"] = "intruder", ["name"] = "intruder", ["role"] = "Admin" },
        });

        foreach (var token in new[]
        {
            Token("some-other-signing-key-that-is-long-enough-0123456789", DateTime.UtcNow.AddHours(1)),
            Token(OrchestratorApiFactory.TestSigningKey, DateTime.UtcNow.AddMinutes(-10)),
            "not-a-jwt",
        })
        {
            var client = _factory.CreateAnonymousClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        }
    }

    [Fact]
    public async Task Only_admins_can_change_provider_api_keys()
    {
        var body = new { apiKey = "sk-ant-0123456789abcdefghij" };
        var operatorClient = _factory.CreateClientFor("ops-1", "Operator");

        Assert.Equal(HttpStatusCode.OK, (await operatorClient.GetAsync("/api/providers")).StatusCode);
        var put = await operatorClient.PutAsJsonAsync("/api/providers/Anthropic/api-key", body, ApiClient.Json);
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        Assert.Equal("application/problem+json", put.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorClient.DeleteAsync("/api/providers/Anthropic/api-key")).StatusCode);

        var providers = await operatorClient.GetFromJsonAsync<List<LlmProviderStatusDto>>("/api/providers", ApiClient.Json);
        Assert.False(providers!.Single(p => p.Provider == LlmProviderKind.Anthropic).Configured);

        var admin = _factory.CreateClientFor("admin-1", "Admin");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/providers/Anthropic/api-key", body, ApiClient.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/api/providers/Anthropic/api-key")).StatusCode);
    }

    [Fact]
    public async Task Operators_cannot_steer_someone_elses_workflow_but_admins_can()
    {
        var owner = _factory.CreateClientFor("alice", "Operator");
        var intruder = _factory.CreateClientFor("mallory", "Operator");
        var admin = _factory.CreateClientFor("root", "Admin");

        var created = await owner.CreateAsync(new { goal = Goal });
        Assert.Equal("alice", created.CreatedBy);
        var paused = await owner.WaitForAsync(created.Id, WorkflowStatus.AwaitingApproval);
        var stepId = paused.PendingApprovalStepId!.Value;

        // Other operators can watch the run, but not decide or cancel it.
        Assert.Equal(HttpStatusCode.OK, (await intruder.GetAsync($"/api/workflows/{created.Id}")).StatusCode);
        var approve = await intruder.PostAsJsonAsync($"/api/workflows/{created.Id}/approvals", new { stepId, decision = "Approve" }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);
        Assert.Equal("application/problem+json", approve.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Forbidden, (await intruder.PostAsync($"/api/workflows/{created.Id}/cancel", null)).StatusCode);

        var stillPaused = await owner.GetWorkflowAsync(created.Id);
        Assert.Equal(WorkflowStatus.AwaitingApproval, stillPaused.Status);
        Assert.Equal(stepId, stillPaused.PendingApprovalStepId);

        // An admin may act on any workflow.
        var adminApproval = await admin.PostAsJsonAsync($"/api/workflows/{created.Id}/approvals", new { stepId, decision = "Approve" }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.Accepted, adminApproval.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync($"/api/workflows/{created.Id}/cancel", null)).StatusCode);
        await owner.WaitForAsync(created.Id, WorkflowStatus.Cancelled, WorkflowStatus.Completed);
    }

    [Fact]
    public async Task Demo_tokens_sign_in_with_the_requested_role()
    {
        var anonymous = _factory.CreateAnonymousClient();

        var response = await anonymous.PostAsJsonAsync("/api/auth/demo-token", new { role = "admin" });
        response.EnsureSuccessStatusCode();
        var issued = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bearer", issued.GetProperty("tokenType").GetString());
        Assert.Equal("Admin", issued.GetProperty("user").GetProperty("role").GetString());
        Assert.True(issued.GetProperty("expiresAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddHours(1));

        var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued.GetProperty("accessToken").GetString());
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("demo:admin", me.GetProperty("id").GetString());
        Assert.Equal("Admin", me.GetProperty("role").GetString());
        Assert.Equal("demo", me.GetProperty("authMethod").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/auth/demo-token", new { role = "Root" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/auth/demo-token", new { name = "Bad Name!" })).StatusCode);
    }

    [Fact]
    public async Task Demo_tokens_are_unavailable_unless_enabled()
    {
        using var factory = OrchestratorApiFactory.WithOverrides(new Dictionary<string, string?> { ["Auth:DemoTokens:Enabled"] = "false" });
        var anonymous = factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.PostAsJsonAsync("/api/auth/demo-token", new { role = "Admin" })).StatusCode);
        var config = await anonymous.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(config.GetProperty("demoTokensEnabled").GetBoolean());
    }

    [Fact]
    public async Task Api_keys_authenticate_machine_clients_by_hash()
    {
        const string key = "ci-bot-key-0123456789-abcdefghijklmnopqrstuvwxyz";
        using var factory = OrchestratorApiFactory.WithOverrides(new Dictionary<string, string?>
        {
            ["Auth:ApiKeys:0:Name"] = "ci-bot",
            ["Auth:ApiKeys:0:Role"] = "Admin",
            ["Auth:ApiKeys:0:KeySha256"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
        });

        var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("apikey:ci-bot", me.GetProperty("id").GetString());
        Assert.Equal("Admin", me.GetProperty("role").GetString());
        Assert.Equal("api_key", me.GetProperty("authMethod").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("/api/providers/OpenAI/api-key")).StatusCode);

        var wrong = factory.CreateAnonymousClient();
        wrong.DefaultRequestHeaders.Add("X-Api-Key", key + "x");
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Workflow_creation_is_rate_limited_per_user()
    {
        using var factory = OrchestratorApiFactory.WithOverrides(new Dictionary<string, string?> { ["RateLimiting:WorkflowCreatesPerMinute"] = "2" });
        var client = factory.CreateClientFor("burst-user", "Operator");

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/workflows", new { goal = Goal }, ApiClient.Json)).StatusCode);
        }

        var limited = await client.PostAsJsonAsync("/api/workflows", new { goal = Goal }, ApiClient.Json);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        // Reads use a separate budget and other users have their own partition.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/workflows")).StatusCode);
        var other = factory.CreateClientFor("calm-user", "Operator");
        Assert.Equal(HttpStatusCode.Created, (await other.PostAsJsonAsync("/api/workflows", new { goal = Goal }, ApiClient.Json)).StatusCode);
    }
}

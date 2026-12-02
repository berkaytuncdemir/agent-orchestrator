using System.Collections.Concurrent;
using System.Text.Json;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.UnitTests.Fakes;

/// <summary>
/// Deterministic provider for tests. Produces schema-valid JSON for every purpose; behaviour such
/// as "critic always rejects" or "first answer is malformed" is configured per test.
/// </summary>
public sealed class ScriptedLlmProvider : ILlmProvider, ILlmProviderResolver
{
    private int _malformedRemaining;

    public LlmProviderKind Kind => LlmProviderKind.Mock;

    public ConcurrentQueue<LlmRequest> Requests { get; } = new();

    /// <summary>Plan tasks as (id, role, dependsOn, requiresApproval).</summary>
    public IReadOnlyList<(string Id, string Role, string[] DependsOn, bool RequiresApproval)> PlanTasks { get; set; } =
        new[]
        {
            ("t1", "researcher", Array.Empty<string>(), false),
            ("t2", "architect", new[] { "t1" }, false),
        };

    /// <summary>Number of critic reviews (per task title) that request a revision before approving.</summary>
    public int RejectionsPerTask { get; set; }

    public bool CriticAlwaysRejects { get; set; }

    public int MalformedResponses
    {
        get => _malformedRemaining;
        set => _malformedRemaining = value;
    }

    public HashSet<LlmProviderKind> ConfiguredProviders { get; } = new() { LlmProviderKind.Mock };

    private readonly ConcurrentDictionary<string, int> _reviewsByTask = new();

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Enqueue(request);

        if (Interlocked.Decrement(ref _malformedRemaining) >= 0)
        {
            return Respond(request, "I think the answer is: {\"oops\": ");
        }

        var json = request.Context.Purpose switch
        {
            LlmPurpose.Plan => Plan(),
            LlmPurpose.Execute => Work(request.Context.TaskTitle ?? "task", request.Context.Iteration),
            LlmPurpose.Review => Review(request.Context.TaskTitle ?? "task"),
            LlmPurpose.Synthesize => Report(),
            _ => throw new InvalidOperationException(),
        };

        return Respond(request, "```json\n" + json + "\n```");
    }

    public LlmProviderKind ResolveEffectiveKind(LlmProviderKind requested) =>
        ConfiguredProviders.Contains(requested) ? requested : LlmProviderKind.Mock;

    public bool IsConfigured(LlmProviderKind kind) => ConfiguredProviders.Contains(kind);

    public ILlmProvider Get(LlmProviderKind kind) => this;

    private static Task<LlmResponse> Respond(LlmRequest request, string content) =>
        Task.FromResult(new LlmResponse(content, request.Model, LlmProviderKind.Mock, 1_000, 500, "stop"));

    private string Plan() => JsonSerializer.Serialize(new
    {
        reasoning = new[] { "Goal has an analysis part and a design part." },
        summary = "Research first, then design.",
        tasks = PlanTasks.Select(t => new
        {
            id = t.Id,
            role = t.Role,
            title = $"Task {t.Id}",
            instruction = $"Do the work for {t.Id}.",
            dependsOn = t.DependsOn,
            requiresHumanApproval = t.RequiresApproval,
        }),
    });

    private static string Work(string title, int iteration) => JsonSerializer.Serialize(new
    {
        thoughts = new[] { $"Working on {title}.", $"Iteration {iteration}." },
        summary = $"Deliverable for {title}.",
        content = $"## {title}\n\nA complete deliverable for {title}, iteration {iteration}, with enough detail to be reviewed.",
        keyDecisions = new[] { "Use PostgreSQL" },
        openQuestions = Array.Empty<string>(),
        confidence = 0.8,
    });

    private string Review(string title)
    {
        var count = _reviewsByTask.AddOrUpdate(title, 1, (_, c) => c + 1);
        var reject = CriticAlwaysRejects || count <= RejectionsPerTask;
        return JsonSerializer.Serialize(new
        {
            reasoning = new[] { "Checked completeness." },
            verdict = reject ? "revision_requested" : "approved",
            score = reject ? 4 : 9,
            issues = reject
                ? new object[] { new { severity = "high", description = "Missing indexes.", suggestion = "Add indexes." } }
                : Array.Empty<object>(),
            feedback = reject ? "Add the missing indexes." : "Looks good.",
        });
    }

    private static string Report() => JsonSerializer.Serialize(new
    {
        title = "Final report",
        executiveSummary = "Everything is designed.",
        sections = new[] { new { heading = "Design", content = "Details." } },
        risks = new[] { "Scaling" },
        nextSteps = new[] { "Implement" },
    });
}

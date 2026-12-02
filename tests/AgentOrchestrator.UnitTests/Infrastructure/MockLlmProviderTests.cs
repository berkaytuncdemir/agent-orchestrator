using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Infrastructure.Llm;
using AgentOrchestrator.Infrastructure.Llm.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.UnitTests.Infrastructure;

public class MockLlmProviderTests
{
    private const string TurkishGoal = "E-ticaret mikroservis mimarisi için veritabanı şemasını tasarla, güvenlik risklerini analiz et ve API uç noktalarını dokümante et";
    private static readonly StructuredOutputValidationContext Validation = new(6);

    private static MockLlmProvider Create(Action<MockProviderOptions>? configure = null)
    {
        var options = new LlmOptions { Mock = { LatencyMultiplier = 0, MalformedResponseRate = 0 } };
        configure?.Invoke(options.Mock);
        return new MockLlmProvider(Options.Create(options), Options.Create(new OrchestratorOptions()), TimeProvider.System, NullLogger<MockLlmProvider>.Instance);
    }

    private static LlmRequest Request(StructuredOutputSchema schema, LlmPurpose purpose, string? title = null, int iteration = 1, string prompt = "Do it.", Guid? runId = null) => new()
    {
        Model = "mock-sim-1",
        SystemPrompt = "system",
        Messages = new[] { new LlmChatMessage(LlmChatRole.User, prompt) },
        ResponseSchema = schema,
        Context = new LlmRequestContext(runId ?? Guid.NewGuid(), Guid.NewGuid(), AgentRole.Orchestrator, purpose, TurkishGoal, title, iteration, 1),
    };

    [Fact]
    public async Task Plan_is_schema_valid_and_reflects_the_goal()
    {
        var response = await Create().CompleteAsync(Request(ExecutionPlanOutput.Schema, LlmPurpose.Plan), CancellationToken.None);
        var plan = StructuredOutputParser.Parse<ExecutionPlanOutput>(response.Content, Validation);

        Assert.True(plan.IsSuccess, string.Join("; ", plan.Errors));
        Assert.Equal(4, plan.Value!.Tasks.Count);
        Assert.Contains(plan.Value.Tasks, t => t.Title == "Veritabanı şeması tasarımı" && t.RequiresHumanApproval);
        Assert.Contains(plan.Value.Tasks, t => t.Title == "Güvenlik risk analizi" && t.Role == PlanTaskRole.Researcher);
        Assert.True(response.PromptTokens > 0 && response.CompletionTokens > 0);
    }

    [Theory]
    [InlineData("Gereksinim ve kapsam analizi")]
    [InlineData("Veritabanı şeması tasarımı")]
    [InlineData("Güvenlik risk analizi")]
    [InlineData("API uç noktaları ve dokümantasyon")]
    public async Task Work_output_is_schema_valid_for_every_task_kind(string title)
    {
        var response = await Create().CompleteAsync(Request(AgentWorkOutput.Schema, LlmPurpose.Execute, title), CancellationToken.None);
        var work = StructuredOutputParser.Parse<AgentWorkOutput>(response.Content, Validation);
        Assert.True(work.IsSuccess, string.Join("; ", work.Errors));
    }

    [Fact]
    public async Task Revisions_reference_the_feedback()
    {
        const string prompt = "## Revision 2: feedback from the Critic\n**Karar:** Revizyon\n- [High] Missing locking → Add version column\n\n## Your previous version\nold";
        var response = await Create().CompleteAsync(Request(AgentWorkOutput.Schema, LlmPurpose.Execute, "Veritabanı şeması tasarımı", 2, prompt), CancellationToken.None);
        var work = StructuredOutputParser.Parse<AgentWorkOutput>(response.Content, Validation);

        Assert.True(work.IsSuccess);
        Assert.Contains("Missing locking", work.Value!.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Final_report_rebuilds_sections_from_task_outputs()
    {
        const string prompt = "## Goal\nx\n\n## Approved task outputs\n### Veritabanı şeması tasarımı (Architect)\n## DDL\ncontent A\n\n### Güvenlik risk analizi (Researcher)\ncontent B\n\nWrite the final report.";
        var response = await Create().CompleteAsync(Request(FinalReportOutput.Schema, LlmPurpose.Synthesize, prompt: prompt), CancellationToken.None);
        var report = StructuredOutputParser.Parse<FinalReportOutput>(response.Content, Validation);

        Assert.True(report.IsSuccess, string.Join("; ", report.Errors));
        Assert.Equal(new[] { "Veritabanı şeması tasarımı", "Güvenlik risk analizi" }, report.Value!.Sections.Select(s => s.Heading));
    }

    [Fact]
    public async Task Critic_rejects_sometimes_and_always_approves_by_the_third_iteration()
    {
        var provider = Create(o => { o.CriticRejectionRate = 0.35; o.StubbornTaskRate = 0; });
        var rejectionsFirst = 0;
        const int runs = 300;
        for (var i = 0; i < runs; i++)
        {
            var runId = Guid.NewGuid();
            var first = await provider.CompleteAsync(Request(ReviewOutput.Schema, LlmPurpose.Review, "Task", 1, runId: runId), CancellationToken.None);
            var review = StructuredOutputParser.Parse<ReviewOutput>(first.Content, Validation);
            Assert.True(review.IsSuccess, string.Join("; ", review.Errors));
            rejectionsFirst += review.Value!.Verdict == ReviewVerdict.RevisionRequested ? 1 : 0;

            var third = await provider.CompleteAsync(Request(ReviewOutput.Schema, LlmPurpose.Review, "Task", 3, runId: runId), CancellationToken.None);
            Assert.Equal(ReviewVerdict.Approved, StructuredOutputParser.Parse<ReviewOutput>(third.Content, Validation).Value!.Verdict);
        }

        var rate = rejectionsFirst / (double)runs;
        Assert.InRange(rate, 0.25, 0.45);
    }

    [Fact]
    public async Task Stubborn_tasks_are_never_approved()
    {
        var provider = Create(o => o.StubbornTaskRate = 1);
        for (var iteration = 1; iteration <= 5; iteration++)
        {
            var response = await provider.CompleteAsync(Request(ReviewOutput.Schema, LlmPurpose.Review, "Task", iteration), CancellationToken.None);
            Assert.Equal(ReviewVerdict.RevisionRequested, StructuredOutputParser.Parse<ReviewOutput>(response.Content, Validation).Value!.Verdict);
        }
    }

    [Fact]
    public async Task Malformed_responses_only_affect_first_attempts()
    {
        var provider = Create(o => o.MalformedResponseRate = 1);
        var first = await provider.CompleteAsync(Request(ExecutionPlanOutput.Schema, LlmPurpose.Plan), CancellationToken.None);
        Assert.False(StructuredOutputParser.Parse<ExecutionPlanOutput>(first.Content, Validation).IsSuccess);

        var retry = Request(ExecutionPlanOutput.Schema, LlmPurpose.Plan);
        retry = retry with { Context = retry.Context with { Attempt = 2 } };
        var second = await provider.CompleteAsync(retry, CancellationToken.None);
        Assert.True(StructuredOutputParser.Parse<ExecutionPlanOutput>(second.Content, Validation).IsSuccess);
    }

    [Fact]
    public async Task English_goals_produce_english_content()
    {
        var request = Request(ExecutionPlanOutput.Schema, LlmPurpose.Plan);
        request = request with { Context = request.Context with { Goal = "Design the database schema for an online shop and document the REST API" } };
        var response = await Create().CompleteAsync(request, CancellationToken.None);
        var plan = StructuredOutputParser.Parse<ExecutionPlanOutput>(response.Content, Validation);
        Assert.Contains(plan.Value!.Tasks, t => t.Title == "Database schema design");
    }
}

using System.Security.Cryptography;
using System.Text;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Infrastructure.Llm.Mock;

/// <summary>
/// Simulation provider used when no API key is configured. It returns JSON that satisfies the
/// requested schema, waits for a realistic, size-dependent latency, reports plausible token usage
/// and deliberately exercises the engine's resilience paths: the Critic sometimes requests
/// revisions, some tasks never satisfy it (circuit breaker) and an occasional first attempt is
/// truncated (structured-output repair). Behaviour is deterministic per workflow for a given seed.
/// </summary>
public sealed class MockLlmProvider : ILlmProvider
{
    private const string FeedbackMarker = "feedback from";
    private const string PreviousVersionMarker = "## Your previous version";

    private readonly MockProviderOptions _options;
    private readonly OrchestratorOptions _orchestrator;
    private readonly TimeProvider _time;
    private readonly ILogger<MockLlmProvider> _logger;

    public MockLlmProvider(
        IOptions<LlmOptions> options,
        IOptions<OrchestratorOptions> orchestratorOptions,
        TimeProvider time,
        ILogger<MockLlmProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(orchestratorOptions);
        _options = options.Value.Mock;
        _orchestrator = orchestratorOptions.Value;
        _time = time;
        _logger = logger;
    }

    public LlmProviderKind Kind => LlmProviderKind.Mock;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var context = request.Context;
        var scenario = MockScenario.From(context.Goal);
        var random = new Random(SeedFor(context.WorkflowRunId, context.StepId, context.Attempt, request.Messages.Count));
        var userPrompt = request.Messages.Count > 0 ? request.Messages[0].Content : string.Empty;

        var content = request.ResponseSchema?.Name switch
        {
            "execution_plan" => MockContentGenerator.Plan(scenario, _orchestrator.MaxPlanTasks),
            "agent_work_output" => MockContentGenerator.Work(scenario, context.TaskTitle, context.Iteration, ExtractFeedback(userPrompt)),
            "review_result" => MockContentGenerator.Review(scenario, context.TaskTitle, ShouldApprove(context), context.Iteration),
            "final_report" => MockContentGenerator.Report(scenario, userPrompt),
            null => scenario.T("Simülasyon modu: yapılandırılmış şema istenmedi.", "Simulation mode: no structured schema was requested."),
            var other => throw new LlmProviderException(Kind, $"The simulation provider does not know schema '{other}'.", isTransient: false),
        };

        // Occasionally truncate a first attempt so the repair loop is visible in the dashboard.
        if (request.ResponseSchema is not null && context.Attempt == 1 && random.NextDouble() < _options.MalformedResponseRate)
        {
            content = content[..(content.Length / 2)];
            _logger.LogDebug("Simulating a truncated response for {Role} in workflow {WorkflowRunId}", context.Role, context.WorkflowRunId);
        }

        var promptTokens = TokenEstimator.Estimate(request.SystemPrompt)
            + request.Messages.Sum(m => TokenEstimator.Estimate(m.Content))
            + TokenEstimator.Estimate(request.ResponseSchema?.JsonSchema);
        var completionTokens = TokenEstimator.Estimate(content);

        var latency = SimulatedLatency(context.Purpose, completionTokens, random);
        if (latency > TimeSpan.Zero)
        {
            await Task.Delay(latency, _time, cancellationToken).ConfigureAwait(false);
        }

        return new LlmResponse(content, request.Model, Kind, promptTokens, completionTokens, "stop", latency);
    }

    /// <summary>
    /// Critic behaviour: a fraction of tasks are "stubborn" and never approved (trips the circuit
    /// breaker); the rest are rejected on early iterations with decreasing probability.
    /// </summary>
    private bool ShouldApprove(LlmRequestContext context)
    {
        var taskRoll = UnitInterval(context.WorkflowRunId, context.TaskTitle ?? string.Empty, "stubborn");
        if (taskRoll < _options.StubbornTaskRate)
        {
            return false;
        }

        var iterationRoll = UnitInterval(context.WorkflowRunId, context.TaskTitle ?? string.Empty, $"iteration-{context.Iteration}");
        return context.Iteration switch
        {
            1 => iterationRoll >= _options.CriticRejectionRate,
            2 => iterationRoll >= _options.CriticRejectionRate / 2,
            _ => true,
        };
    }

    private TimeSpan SimulatedLatency(LlmPurpose purpose, int completionTokens, Random random)
    {
        if (_options.LatencyMultiplier <= 0)
        {
            return TimeSpan.Zero;
        }

        var baseMs = purpose switch
        {
            LlmPurpose.Plan => 1_400,
            LlmPurpose.Execute => 2_000,
            LlmPurpose.Review => 1_100,
            _ => 2_400,
        };

        var jitter = 0.65 + (random.NextDouble() * 0.7);
        var milliseconds = ((baseMs + (completionTokens * 1.2)) * jitter) * _options.LatencyMultiplier;
        var clamped = Math.Clamp(milliseconds, _options.MinLatencyMs * _options.LatencyMultiplier, _options.MaxLatencyMs * _options.LatencyMultiplier);
        return TimeSpan.FromMilliseconds(clamped);
    }

    private static string? ExtractFeedback(string userPrompt)
    {
        var start = userPrompt.IndexOf(FeedbackMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var lineEnd = userPrompt.IndexOf('\n', start);
        if (lineEnd < 0)
        {
            return null;
        }

        var end = userPrompt.IndexOf(PreviousVersionMarker, lineEnd, StringComparison.Ordinal);
        var feedback = (end < 0 ? userPrompt[lineEnd..] : userPrompt[lineEnd..end]).Trim();
        return feedback.Length == 0 ? null : feedback;
    }

    private int SeedFor(Guid workflowRunId, Guid stepId, int attempt, int messageCount)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{_options.Seed}|{workflowRunId}|{stepId}|{attempt}|{messageCount}"));
        return BitConverter.ToInt32(bytes, 0);
    }

    /// <summary>Stable pseudo-random number in [0, 1) derived from the inputs (stable across processes).</summary>
    private double UnitInterval(Guid workflowRunId, string key, string salt)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{_options.Seed}|{workflowRunId}|{key}|{salt}"));
        return BitConverter.ToUInt32(bytes, 0) / ((double)uint.MaxValue + 1);
    }
}

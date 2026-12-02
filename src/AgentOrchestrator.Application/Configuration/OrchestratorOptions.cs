using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Application.Configuration;

/// <summary>Engine configuration, bound from the <c>Orchestrator</c> configuration section.</summary>
public sealed class OrchestratorOptions
{
    public const string SectionName = "Orchestrator";

    /// <summary>Critic revisions per task before the circuit breaker trips.</summary>
    public int MaxRevisions { get; set; } = 3;

    /// <summary>Human revisions per task (prevents endless approve/revise ping-pong).</summary>
    public int MaxHumanRevisions { get; set; } = 3;

    public bool RequireApprovalForArchitecture { get; set; } = true;

    public CircuitBreakerAction CircuitBreakerAction { get; set; } = CircuitBreakerAction.AcceptLastOutput;

    /// <summary>Minimum critic score (0-10) for an output to be accepted, together with an "approved" verdict.</summary>
    public int MinAcceptScore { get; set; } = 7;

    public TimeSpan HumanApprovalTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Extra attempts when a model returns JSON that does not match the schema.</summary>
    public int MaxStructuredOutputRetries { get; set; } = 2;

    /// <summary>Upper bound on tasks the orchestrator may plan (domain hard limit is 12).</summary>
    public int MaxPlanTasks { get; set; } = 6;

    /// <summary>Characters of each dependency output passed to downstream agents.</summary>
    public int MaxContextCharactersPerDependency { get; set; } = 6_000;

    public int MaxOutputTokens { get; set; } = 16_000;

    /// <summary>Optional sampling temperature. Leave null for models that reject sampling parameters.</summary>
    public double? Temperature { get; set; }

    public LlmProviderKind DefaultProvider { get; set; } = LlmProviderKind.Mock;

    public ProviderModelOptions Models { get; set; } = new();

    /// <summary>Price overrides in USD per million tokens, keyed by model id or model-id prefix.</summary>
    public Dictionary<string, ModelPriceOptions> Pricing { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public ExecutionPolicy ToPolicy(int? maxRevisionsOverride = null, bool? requireApprovalOverride = null) =>
        new(
            maxRevisionsOverride ?? MaxRevisions,
            requireApprovalOverride ?? RequireApprovalForArchitecture,
            CircuitBreakerAction,
            MaxHumanRevisions);

    public string DefaultModelFor(LlmProviderKind provider) => provider switch
    {
        LlmProviderKind.OpenAI => Models.OpenAI,
        LlmProviderKind.Anthropic => Models.Anthropic,
        _ => Models.Mock,
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MaxRevisions is < 0 or > ExecutionPolicy.AbsoluteMaxRevisions)
        {
            errors.Add($"{nameof(MaxRevisions)} must be between 0 and {ExecutionPolicy.AbsoluteMaxRevisions}.");
        }

        if (MaxHumanRevisions is < 0 or > ExecutionPolicy.AbsoluteMaxHumanRevisions)
        {
            errors.Add($"{nameof(MaxHumanRevisions)} must be between 0 and {ExecutionPolicy.AbsoluteMaxHumanRevisions}.");
        }

        if (MinAcceptScore is < 0 or > 10)
        {
            errors.Add($"{nameof(MinAcceptScore)} must be between 0 and 10.");
        }

        if (HumanApprovalTimeout <= TimeSpan.Zero)
        {
            errors.Add($"{nameof(HumanApprovalTimeout)} must be positive.");
        }

        if (MaxStructuredOutputRetries is < 0 or > 5)
        {
            errors.Add($"{nameof(MaxStructuredOutputRetries)} must be between 0 and 5.");
        }

        if (MaxPlanTasks is < 1 or > Domain.Entities.WorkflowRun.MaxPlanTasks)
        {
            errors.Add($"{nameof(MaxPlanTasks)} must be between 1 and {Domain.Entities.WorkflowRun.MaxPlanTasks}.");
        }

        if (MaxContextCharactersPerDependency < 500)
        {
            errors.Add($"{nameof(MaxContextCharactersPerDependency)} must be at least 500.");
        }

        if (MaxOutputTokens is < 256 or > 128_000)
        {
            errors.Add($"{nameof(MaxOutputTokens)} must be between 256 and 128000.");
        }

        if (string.IsNullOrWhiteSpace(Models.Mock) || string.IsNullOrWhiteSpace(Models.OpenAI) || string.IsNullOrWhiteSpace(Models.Anthropic))
        {
            errors.Add("Every provider needs a default model.");
        }

        foreach (var (model, price) in Pricing)
        {
            if (price.InputPerMillion < 0 || price.OutputPerMillion < 0)
            {
                errors.Add($"Pricing for '{model}' must not be negative.");
            }
        }

        return errors;
    }
}

public sealed class ProviderModelOptions
{
    public string Mock { get; set; } = "mock-sim-1";

    public string OpenAI { get; set; } = "gpt-4o-mini";

    public string Anthropic { get; set; } = "claude-opus-5-5";
}

public sealed class ModelPriceOptions
{
    public decimal InputPerMillion { get; set; }

    public decimal OutputPerMillion { get; set; }
}

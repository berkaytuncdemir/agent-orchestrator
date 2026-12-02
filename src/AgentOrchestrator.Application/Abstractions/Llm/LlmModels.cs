using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Abstractions.Llm;

public enum LlmChatRole
{
    User = 0,
    Assistant = 1,
}

public sealed record LlmChatMessage(LlmChatRole Role, string Content);

/// <summary>
/// A JSON schema the provider must constrain its answer to (OpenAI <c>response_format.json_schema</c>,
/// Anthropic <c>output_config.format</c>). <see cref="JsonSchema"/> is a strict schema document.
/// </summary>
public sealed record StructuredOutputSchema(string Name, string Description, string JsonSchema);

/// <summary>Why an agent is calling the model. Lets the simulation provider shape realistic answers.</summary>
public enum LlmPurpose
{
    Plan = 0,
    Execute = 1,
    Review = 2,
    Synthesize = 3,
}

/// <summary>Provider-neutral completion request.</summary>
public sealed record LlmRequest
{
    public required string Model { get; init; }

    public required string SystemPrompt { get; init; }

    public required IReadOnlyList<LlmChatMessage> Messages { get; init; }

    public StructuredOutputSchema? ResponseSchema { get; init; }

    public int MaxOutputTokens { get; init; } = 16_000;

    /// <summary>Optional sampling temperature; null lets the provider use its default (required for models that reject it).</summary>
    public double? Temperature { get; init; }

    public required LlmRequestContext Context { get; init; }
}

/// <summary>Correlation data that travels with a request (logging, tracing, simulation).</summary>
public sealed record LlmRequestContext(
    Guid WorkflowRunId,
    Guid StepId,
    AgentRole Role,
    LlmPurpose Purpose,
    string Goal,
    string? TaskTitle,
    int Iteration,
    int Attempt);

/// <summary>Provider-neutral completion response.</summary>
public sealed record LlmResponse(
    string Content,
    string Model,
    LlmProviderKind Provider,
    int PromptTokens,
    int CompletionTokens,
    string FinishReason,
    TimeSpan? ProviderLatency = null);

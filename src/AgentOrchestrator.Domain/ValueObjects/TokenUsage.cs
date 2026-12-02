using AgentOrchestrator.Domain.Exceptions;

namespace AgentOrchestrator.Domain.ValueObjects;

/// <summary>
/// Immutable token accounting for one or more LLM calls, including an estimated cost in USD.
/// </summary>
public sealed record TokenUsage
{
    public static readonly TokenUsage Zero = new(0, 0, 0m);

    public TokenUsage(int promptTokens, int completionTokens, decimal estimatedCostUsd)
    {
        if (promptTokens < 0)
        {
            throw new DomainException("Prompt tokens must not be negative.");
        }

        if (completionTokens < 0)
        {
            throw new DomainException("Completion tokens must not be negative.");
        }

        if (estimatedCostUsd < 0)
        {
            throw new DomainException("Estimated cost must not be negative.");
        }

        PromptTokens = promptTokens;
        CompletionTokens = completionTokens;
        EstimatedCostUsd = decimal.Round(estimatedCostUsd, 6, MidpointRounding.AwayFromZero);
    }

    public int PromptTokens { get; }

    public int CompletionTokens { get; }

    public decimal EstimatedCostUsd { get; }

    public int TotalTokens => PromptTokens + CompletionTokens;

    public TokenUsage Add(TokenUsage other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new TokenUsage(
            checked(PromptTokens + other.PromptTokens),
            checked(CompletionTokens + other.CompletionTokens),
            EstimatedCostUsd + other.EstimatedCostUsd);
    }

    public static TokenUsage operator +(TokenUsage left, TokenUsage right)
    {
        ArgumentNullException.ThrowIfNull(left);
        return left.Add(right);
    }
}

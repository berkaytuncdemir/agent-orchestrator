using System.Text.Json.Serialization;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.StructuredOutputs;

public enum IssueSeverity
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3,
}

/// <summary>Critic output for one review iteration.</summary>
public sealed record ReviewOutput : IStructuredOutput
{
    [JsonPropertyName("reasoning")]
    public required IReadOnlyList<string> Reasoning { get; init; }

    [JsonPropertyName("verdict")]
    public required ReviewVerdict Verdict { get; init; }

    [JsonPropertyName("score")]
    public required int Score { get; init; }

    [JsonPropertyName("issues")]
    public IReadOnlyList<ReviewIssue> Issues { get; init; } = Array.Empty<ReviewIssue>();

    [JsonPropertyName("feedback")]
    public required string Feedback { get; init; }

    public static StructuredOutputSchema Schema { get; } = new(
        "review_result",
        "A critic's verdict on a specialist's deliverable.",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["reasoning", "verdict", "score", "issues", "feedback"],
          "properties": {
            "reasoning": { "type": "array", "items": { "type": "string" } },
            "verdict": { "type": "string", "enum": ["approved", "revision_requested"] },
            "score": { "type": "integer", "description": "Quality score from 0 (unusable) to 10 (excellent)." },
            "issues": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["severity", "description", "suggestion"],
                "properties": {
                  "severity": { "type": "string", "enum": ["low", "medium", "high", "critical"] },
                  "description": { "type": "string" },
                  "suggestion": { "type": "string" }
                }
              }
            },
            "feedback": { "type": "string", "description": "Actionable feedback addressed to the author." }
          }
        }
        """);

    public IReadOnlyList<string> Validate(StructuredOutputValidationContext context)
    {
        var errors = new List<string>();
        if (Score is < 0 or > 10)
        {
            errors.Add("score must be between 0 and 10.");
        }

        if (string.IsNullOrWhiteSpace(Feedback))
        {
            errors.Add("feedback must not be empty.");
        }

        if (Verdict == ReviewVerdict.RevisionRequested && Issues.Count == 0)
        {
            errors.Add("a revision request must list at least one issue.");
        }

        if (Verdict == ReviewVerdict.Approved && Issues.Any(i => i.Severity == IssueSeverity.Critical))
        {
            errors.Add("an output with critical issues cannot be approved.");
        }

        return errors;
    }

    /// <summary>Human-readable feedback sent back to the author and shown in the log.</summary>
    public string ToFeedbackMarkdown()
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine($"**Karar:** {(Verdict == ReviewVerdict.Approved ? "Onaylandı" : "Revizyon istendi")} · **Puan:** {Score}/10");
        builder.AppendLine().AppendLine(Feedback.Trim());
        if (Issues.Count > 0)
        {
            builder.AppendLine().AppendLine("**Bulgular:**");
            foreach (var issue in Issues.OrderByDescending(i => i.Severity))
            {
                builder.AppendLine($"- [{issue.Severity}] {issue.Description.Trim()} → {issue.Suggestion.Trim()}");
            }
        }

        return builder.ToString().Trim();
    }
}

public sealed record ReviewIssue
{
    [JsonPropertyName("severity")]
    public required IssueSeverity Severity { get; init; }

    [JsonPropertyName("description")]
    public required string Description { get; init; }

    [JsonPropertyName("suggestion")]
    public required string Suggestion { get; init; }
}

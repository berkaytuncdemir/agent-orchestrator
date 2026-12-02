using System.Text.Json.Serialization;
using AgentOrchestrator.Application.Abstractions.Llm;

namespace AgentOrchestrator.Application.StructuredOutputs;

/// <summary>Output of a specialist (Researcher / Architect) for one task.</summary>
public sealed record AgentWorkOutput : IStructuredOutput
{
    [JsonPropertyName("thoughts")]
    public required IReadOnlyList<string> Thoughts { get; init; }

    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    [JsonPropertyName("content")]
    public required string Content { get; init; }

    [JsonPropertyName("keyDecisions")]
    public IReadOnlyList<string> KeyDecisions { get; init; } = Array.Empty<string>();

    [JsonPropertyName("openQuestions")]
    public IReadOnlyList<string> OpenQuestions { get; init; } = Array.Empty<string>();

    [JsonPropertyName("confidence")]
    public double Confidence { get; init; }

    public static StructuredOutputSchema Schema { get; } = new(
        "agent_work_output",
        "The deliverable of a specialist agent for one task.",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["thoughts", "summary", "content", "keyDecisions", "openQuestions", "confidence"],
          "properties": {
            "thoughts": { "type": "array", "description": "Concise reasoning steps worth showing to an engineer.", "items": { "type": "string" } },
            "summary": { "type": "string", "description": "Two or three sentences describing the result." },
            "content": { "type": "string", "description": "The full deliverable in GitHub-flavoured Markdown." },
            "keyDecisions": { "type": "array", "items": { "type": "string" } },
            "openQuestions": { "type": "array", "items": { "type": "string" } },
            "confidence": { "type": "number", "description": "Self-assessed confidence between 0 and 1." }
          }
        }
        """);

    public IReadOnlyList<string> Validate(StructuredOutputValidationContext context)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Summary))
        {
            errors.Add("summary must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(Content) || Content.Trim().Length < 40)
        {
            errors.Add("content must contain the full deliverable (at least 40 characters).");
        }

        if (Confidence is < 0 or > 1 || double.IsNaN(Confidence))
        {
            errors.Add("confidence must be between 0 and 1.");
        }

        return errors;
    }

    /// <summary>Markdown stored as the step output and shown in the UI.</summary>
    public string ToMarkdown()
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine(Content.Trim());
        AppendList(builder, "Temel Kararlar", KeyDecisions);
        AppendList(builder, "Açık Sorular", OpenQuestions);
        return builder.ToString().Trim();
    }

    private static void AppendList(System.Text.StringBuilder builder, string heading, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        builder.AppendLine().AppendLine($"### {heading}");
        foreach (var item in items.Where(i => !string.IsNullOrWhiteSpace(i)))
        {
            builder.AppendLine($"- {item.Trim()}");
        }
    }
}

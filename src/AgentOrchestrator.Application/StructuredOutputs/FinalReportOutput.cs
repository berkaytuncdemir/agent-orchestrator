using System.Text;
using System.Text.Json.Serialization;
using AgentOrchestrator.Application.Abstractions.Llm;

namespace AgentOrchestrator.Application.StructuredOutputs;

/// <summary>Orchestrator output that merges every task into the deliverable for the user.</summary>
public sealed record FinalReportOutput : IStructuredOutput
{
    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("executiveSummary")]
    public required string ExecutiveSummary { get; init; }

    [JsonPropertyName("sections")]
    public required IReadOnlyList<ReportSection> Sections { get; init; }

    [JsonPropertyName("risks")]
    public IReadOnlyList<string> Risks { get; init; } = Array.Empty<string>();

    [JsonPropertyName("nextSteps")]
    public IReadOnlyList<string> NextSteps { get; init; } = Array.Empty<string>();

    public static StructuredOutputSchema Schema { get; } = new(
        "final_report",
        "The consolidated final report for the user's goal.",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["title", "executiveSummary", "sections", "risks", "nextSteps"],
          "properties": {
            "title": { "type": "string" },
            "executiveSummary": { "type": "string" },
            "sections": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["heading", "content"],
                "properties": {
                  "heading": { "type": "string" },
                  "content": { "type": "string", "description": "GitHub-flavoured Markdown." }
                }
              }
            },
            "risks": { "type": "array", "items": { "type": "string" } },
            "nextSteps": { "type": "array", "items": { "type": "string" } }
          }
        }
        """);

    public IReadOnlyList<string> Validate(StructuredOutputValidationContext context)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Title))
        {
            errors.Add("title must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(ExecutiveSummary))
        {
            errors.Add("executiveSummary must not be empty.");
        }

        if (Sections is null || Sections.Count == 0)
        {
            errors.Add("sections must contain at least one section.");
        }
        else if (Sections.Any(s => string.IsNullOrWhiteSpace(s.Heading) || string.IsNullOrWhiteSpace(s.Content)))
        {
            errors.Add("every section needs a heading and content.");
        }

        return errors;
    }

    public string ToMarkdown()
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# {Title.Trim()}").AppendLine();
        builder.AppendLine("## Yönetici Özeti").AppendLine().AppendLine(ExecutiveSummary.Trim());
        foreach (var section in Sections)
        {
            builder.AppendLine().AppendLine($"## {section.Heading.Trim()}").AppendLine().AppendLine(section.Content.Trim());
        }

        AppendList(builder, "Riskler", Risks);
        AppendList(builder, "Sonraki Adımlar", NextSteps);
        return builder.ToString().Trim();
    }

    private static void AppendList(StringBuilder builder, string heading, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        builder.AppendLine().AppendLine($"## {heading}").AppendLine();
        foreach (var item in items.Where(i => !string.IsNullOrWhiteSpace(i)))
        {
            builder.AppendLine($"- {item.Trim()}");
        }
    }
}

public sealed record ReportSection
{
    [JsonPropertyName("heading")]
    public required string Heading { get; init; }

    [JsonPropertyName("content")]
    public required string Content { get; init; }
}

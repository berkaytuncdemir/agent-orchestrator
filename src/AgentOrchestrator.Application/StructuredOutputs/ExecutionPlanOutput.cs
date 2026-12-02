using System.Text.Json.Serialization;
using AgentOrchestrator.Application.Abstractions.Llm;

namespace AgentOrchestrator.Application.StructuredOutputs;

public enum PlanTaskRole
{
    Researcher = 0,
    Architect = 1,
}

/// <summary>Orchestrator output: the goal decomposed into a dependency-ordered task list.</summary>
public sealed record ExecutionPlanOutput : IStructuredOutput
{
    [JsonPropertyName("reasoning")]
    public required IReadOnlyList<string> Reasoning { get; init; }

    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    [JsonPropertyName("tasks")]
    public required IReadOnlyList<PlanTaskOutput> Tasks { get; init; }

    public static StructuredOutputSchema Schema { get; } = new(
        "execution_plan",
        "Decomposition of the user goal into ordered tasks for specialist agents.",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["reasoning", "summary", "tasks"],
          "properties": {
            "reasoning": { "type": "array", "description": "Short planning thoughts, one per item.", "items": { "type": "string" } },
            "summary": { "type": "string", "description": "One-paragraph summary of the plan." },
            "tasks": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["id", "role", "title", "instruction", "dependsOn", "requiresHumanApproval"],
                "properties": {
                  "id": { "type": "string", "description": "Short unique key such as t1, t2." },
                  "role": { "type": "string", "enum": ["researcher", "architect"] },
                  "title": { "type": "string" },
                  "instruction": { "type": "string", "description": "Precise, self-contained instruction for the agent." },
                  "dependsOn": { "type": "array", "description": "Ids of earlier tasks whose output is needed.", "items": { "type": "string" } },
                  "requiresHumanApproval": { "type": "boolean" }
                }
              }
            }
          }
        }
        """);

    public IReadOnlyList<string> Validate(StructuredOutputValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Summary))
        {
            errors.Add("summary must not be empty.");
        }

        if (Tasks is null || Tasks.Count == 0)
        {
            errors.Add("tasks must contain at least one task.");
            return errors;
        }

        if (Tasks.Count > context.MaxPlanTasks)
        {
            errors.Add($"tasks must contain at most {context.MaxPlanTasks} items (got {Tasks.Count}).");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Tasks.Count; i++)
        {
            var task = Tasks[i];
            var label = $"tasks[{i}]";
            if (string.IsNullOrWhiteSpace(task.Id))
            {
                errors.Add($"{label}.id must not be empty.");
                continue;
            }

            if (task.Id.Length > 40)
            {
                errors.Add($"{label}.id must be at most 40 characters.");
            }

            if (string.IsNullOrWhiteSpace(task.Title))
            {
                errors.Add($"{label}.title must not be empty.");
            }

            if (string.IsNullOrWhiteSpace(task.Instruction))
            {
                errors.Add($"{label}.instruction must not be empty.");
            }

            foreach (var dependency in task.DependsOn ?? Array.Empty<string>())
            {
                if (!seen.Contains(dependency))
                {
                    errors.Add($"{label} ('{task.Id}') depends on '{dependency}', which must be the id of an EARLIER task.");
                }
            }

            if (!seen.Add(task.Id))
            {
                errors.Add($"{label}.id '{task.Id}' is duplicated.");
            }
        }

        return errors;
    }
}

public sealed record PlanTaskOutput
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("role")]
    public required PlanTaskRole Role { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("instruction")]
    public required string Instruction { get; init; }

    [JsonPropertyName("dependsOn")]
    public IReadOnlyList<string> DependsOn { get; init; } = Array.Empty<string>();

    [JsonPropertyName("requiresHumanApproval")]
    public bool RequiresHumanApproval { get; init; }
}

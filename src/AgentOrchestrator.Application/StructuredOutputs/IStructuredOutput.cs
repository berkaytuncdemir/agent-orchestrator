using AgentOrchestrator.Application.Abstractions.Llm;

namespace AgentOrchestrator.Application.StructuredOutputs;

/// <summary>
/// A typed agent output with its JSON schema and semantic validation. The schema constrains
/// the provider; <see cref="Validate"/> checks rules a JSON schema cannot express.
/// </summary>
public interface IStructuredOutput
{
    static abstract StructuredOutputSchema Schema { get; }

    IReadOnlyList<string> Validate(StructuredOutputValidationContext context);
}

/// <summary>Limits that depend on configuration rather than on the schema.</summary>
public sealed record StructuredOutputValidationContext(int MaxPlanTasks);

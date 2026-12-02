using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Common.Exceptions;

/// <summary>An agent could not produce output matching its JSON schema within the retry budget.</summary>
public sealed class StructuredOutputException : Exception
{
    public StructuredOutputException(AgentRole role, string schemaName, IReadOnlyList<string> errors, string lastRawContent)
        : base($"{role} agent failed to produce valid '{schemaName}' output: {string.Join("; ", errors)}")
    {
        Role = role;
        SchemaName = schemaName;
        Errors = errors;
        LastRawContent = lastRawContent;
    }

    public AgentRole Role { get; }

    public string SchemaName { get; }

    public IReadOnlyList<string> Errors { get; }

    public string LastRawContent { get; }
}

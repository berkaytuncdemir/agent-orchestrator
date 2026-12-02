using AgentOrchestrator.Domain.Common;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Domain.Entities;

/// <summary>
/// One entry in the inter-agent conversation and telemetry log: a thought, an output,
/// a hand-off, critic feedback, human feedback or a system notice. Messages are append-only.
/// </summary>
public sealed class AgentMessage : Entity
{
    public const int MaxContentLength = 200_000;

    private AgentMessage()
    {
        Content = string.Empty;
        Usage = TokenUsage.Zero;
    }

    internal AgentMessage(
        Guid id,
        Guid workflowRunId,
        long sequence,
        Guid? agentStepId,
        AgentRole fromRole,
        AgentRole? toRole,
        MessageType type,
        string content,
        string? payloadJson,
        TokenUsage usage,
        long? latencyMs,
        DateTime createdAtUtc)
        : base(id)
    {
        WorkflowRunId = workflowRunId;
        Sequence = sequence;
        AgentStepId = agentStepId;
        FromRole = fromRole;
        ToRole = toRole;
        Type = type;
        Content = Guard.NotNullOrWhiteSpace(content, nameof(content), MaxContentLength);
        PayloadJson = string.IsNullOrWhiteSpace(payloadJson) ? null : payloadJson;
        Usage = usage;
        LatencyMs = latencyMs is null ? null : Guard.NotNegative(latencyMs.Value, nameof(latencyMs));
        CreatedAtUtc = Guard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid WorkflowRunId { get; private set; }

    /// <summary>Monotonic, per-workflow ordering key (gap-free, starts at 1).</summary>
    public long Sequence { get; private set; }

    public Guid? AgentStepId { get; private set; }

    public AgentRole FromRole { get; private set; }

    public AgentRole? ToRole { get; private set; }

    public MessageType Type { get; private set; }

    public string Content { get; private set; }

    /// <summary>The validated structured output (JSON) behind this message, when there is one.</summary>
    public string? PayloadJson { get; private set; }

    public TokenUsage Usage { get; private set; }

    public long? LatencyMs { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
}

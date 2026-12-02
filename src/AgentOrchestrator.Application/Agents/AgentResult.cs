using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Application.Agents;

/// <summary>A validated structured output plus the telemetry of the calls that produced it.</summary>
public sealed record AgentResult<T>(
    T Output,
    string OutputJson,
    TokenUsage Usage,
    long LatencyMs,
    string Model,
    int Attempts);

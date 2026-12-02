namespace AgentOrchestrator.Domain.Enums;

/// <summary>Which LLM backend serves a workflow.</summary>
public enum LlmProviderKind
{
    /// <summary>Deterministic simulation with realistic latency; needs no API key.</summary>
    Mock = 0,

    OpenAI = 1,

    Anthropic = 2,
}

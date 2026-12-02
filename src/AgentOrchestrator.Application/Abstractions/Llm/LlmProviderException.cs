using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Abstractions.Llm;

/// <summary>Raised by providers for transport, authentication, rate-limit or refusal failures.</summary>
public sealed class LlmProviderException : Exception
{
    public LlmProviderException(LlmProviderKind provider, string message, bool isTransient, Exception? innerException = null)
        : base(message, innerException)
    {
        Provider = provider;
        IsTransient = isTransient;
    }

    public LlmProviderKind Provider { get; }

    /// <summary>True when retrying the same request later may succeed (429, 5xx, network).</summary>
    public bool IsTransient { get; }
}

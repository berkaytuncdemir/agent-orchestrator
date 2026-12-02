using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Abstractions.Llm;

/// <summary>
/// Chooses the provider for a workflow. A real provider is only used when it is configured
/// (an API key is present); otherwise the resolver falls back to the simulation provider.
/// </summary>
public interface ILlmProviderResolver
{
    /// <summary>Returns the provider that will actually serve a request for <paramref name="requested"/>.</summary>
    LlmProviderKind ResolveEffectiveKind(LlmProviderKind requested);

    bool IsConfigured(LlmProviderKind kind);

    ILlmProvider Get(LlmProviderKind kind);
}

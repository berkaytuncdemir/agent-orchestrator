using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Infrastructure.Llm;

/// <summary>Real providers are used only when a key is available; everything else runs on the simulation.</summary>
public sealed class LlmProviderResolver : ILlmProviderResolver
{
    private readonly Dictionary<LlmProviderKind, ILlmProvider> _providers;
    private readonly ILlmCredentialStore _credentials;

    public LlmProviderResolver(IEnumerable<ILlmProvider> providers, ILlmCredentialStore credentials)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToDictionary(p => p.Kind);
        _credentials = credentials;
    }

    public bool IsConfigured(LlmProviderKind kind) =>
        kind == LlmProviderKind.Mock || (_providers.ContainsKey(kind) && _credentials.HasApiKey(kind));

    public LlmProviderKind ResolveEffectiveKind(LlmProviderKind requested) =>
        IsConfigured(requested) ? requested : LlmProviderKind.Mock;

    public ILlmProvider Get(LlmProviderKind kind) =>
        _providers.TryGetValue(kind, out var provider)
            ? provider
            : throw new LlmProviderException(kind, $"No LLM provider is registered for {kind}.", isTransient: false);
}

using System.Collections.Concurrent;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Infrastructure.Llm;

/// <summary>
/// API keys for real providers. Seeded from configuration and changeable at runtime from the
/// dashboard. Keys live only in memory: they are never persisted, logged or returned by the API.
/// </summary>
public interface ILlmCredentialStore
{
    string? GetApiKey(LlmProviderKind provider);

    void SetApiKey(LlmProviderKind provider, string apiKey);

    void ClearApiKey(LlmProviderKind provider);

    bool HasApiKey(LlmProviderKind provider);
}

public sealed class InMemoryLlmCredentialStore : ILlmCredentialStore
{
    private readonly ConcurrentDictionary<LlmProviderKind, string> _keys = new();

    public InMemoryLlmCredentialStore(IOptions<LlmOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Seed(LlmProviderKind.OpenAI, options.Value.OpenAI.ApiKey);
        Seed(LlmProviderKind.Anthropic, options.Value.Anthropic.ApiKey);
    }

    public string? GetApiKey(LlmProviderKind provider) => _keys.TryGetValue(provider, out var key) ? key : null;

    public bool HasApiKey(LlmProviderKind provider) => _keys.ContainsKey(provider);

    public void SetApiKey(LlmProviderKind provider, string apiKey)
    {
        if (provider == LlmProviderKind.Mock)
        {
            throw new ArgumentException("The simulation provider does not use an API key.", nameof(provider));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        _keys[provider] = apiKey.Trim();
    }

    public void ClearApiKey(LlmProviderKind provider) => _keys.TryRemove(provider, out _);

    private void Seed(LlmProviderKind provider, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            _keys[provider] = apiKey.Trim();
        }
    }
}

using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Abstractions.Llm;

/// <summary>
/// A chat-completion backend (OpenAI, Anthropic or the simulation provider).
/// Implementations live in the Infrastructure layer.
/// </summary>
public interface ILlmProvider
{
    LlmProviderKind Kind { get; }

    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken);
}

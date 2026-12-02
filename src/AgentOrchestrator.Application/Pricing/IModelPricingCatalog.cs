using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Application.Pricing;

public sealed record ModelPrice(decimal InputPerMillion, decimal OutputPerMillion);

/// <summary>Converts token counts into an estimated USD cost per model.</summary>
public interface IModelPricingCatalog
{
    ModelPrice? Find(string model);

    TokenUsage Estimate(string model, int promptTokens, int completionTokens);
}

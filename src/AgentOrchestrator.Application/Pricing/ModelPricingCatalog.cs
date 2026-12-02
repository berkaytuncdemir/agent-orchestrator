using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application.Pricing;

/// <summary>
/// Default list prices (USD per million tokens) merged with configured overrides. Lookup is by
/// exact model id first, then by the longest configured prefix, so dated variants still resolve.
/// Prices are estimates for dashboards, not billing.
/// </summary>
public sealed class ModelPricingCatalog : IModelPricingCatalog
{
    private static readonly IReadOnlyDictionary<string, ModelPrice> Defaults = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase)
    {
        // Simulation: priced like a small hosted model so cost charts stay meaningful in mock mode.
        ["mock-sim-1"] = new(0.50m, 1.50m),

        ["gpt-4o-mini"] = new(0.15m, 0.60m),
        ["gpt-4o"] = new(2.50m, 10.00m),
        ["gpt-4.1-mini"] = new(0.40m, 1.60m),
        ["gpt-4.1"] = new(2.00m, 8.00m),

        ["claude-fable-5-2"] = new(8.00m, 40.00m),
        ["claude-opus-5-5"] = new(4.00m, 20.00m),
        ["claude-sonnet-5-5"] = new(2.00m, 10.00m),
        ["claude-haiku-5-5"] = new(0.10m, 0.50m),
    };

    private readonly Dictionary<string, ModelPrice> _prices;
    private readonly IReadOnlyList<string> _prefixesLongestFirst;

    public ModelPricingCatalog(IOptions<OrchestratorOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var merged = new Dictionary<string, ModelPrice>(Defaults, StringComparer.OrdinalIgnoreCase);
        foreach (var (model, price) in options.Value.Pricing)
        {
            merged[model] = new ModelPrice(price.InputPerMillion, price.OutputPerMillion);
        }

        _prices = merged;
        _prefixesLongestFirst = merged.Keys.OrderByDescending(k => k.Length).ToList();
    }

    public ModelPrice? Find(string model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        if (_prices.TryGetValue(model, out var exact))
        {
            return exact;
        }

        var prefix = _prefixesLongestFirst.FirstOrDefault(p => model.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        return prefix is null ? null : _prices[prefix];
    }

    public TokenUsage Estimate(string model, int promptTokens, int completionTokens)
    {
        var price = Find(model);
        var cost = price is null
            ? 0m
            : ((promptTokens * price.InputPerMillion) + (completionTokens * price.OutputPerMillion)) / 1_000_000m;

        return new TokenUsage(promptTokens, completionTokens, cost);
    }
}

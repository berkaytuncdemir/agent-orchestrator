namespace AgentOrchestrator.Infrastructure.Llm;

/// <summary>Provider settings, bound from the <c>Llm</c> configuration section.</summary>
public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    public OpenAiProviderOptions OpenAI { get; set; } = new();

    public AnthropicProviderOptions Anthropic { get; set; } = new();

    public MockProviderOptions Mock { get; set; } = new();
}

public sealed class OpenAiProviderOptions
{
    /// <summary>Leave empty to run without OpenAI (set via <c>Llm__OpenAI__ApiKey</c> or the providers API).</summary>
    public string? ApiKey { get; set; }

    public Uri BaseUrl { get; set; } = new("https://api.openai.com/v1/");

    public int TimeoutSeconds { get; set; } = 180;

    public int MaxRetries { get; set; } = 2;
}

public sealed class AnthropicProviderOptions
{
    /// <summary>Leave empty to run without Anthropic (set via <c>Llm__Anthropic__ApiKey</c> or the providers API).</summary>
    public string? ApiKey { get; set; }

    public Uri BaseUrl { get; set; } = new("https://api.anthropic.com/");

    /// <summary>Value of the <c>anthropic-version</c> header.</summary>
    public string ApiVersion { get; set; } = "2026-10-21";

    public int TimeoutSeconds { get; set; } = 300;

    public int MaxRetries { get; set; } = 2;

    /// <summary>
    /// Opt in to server-side refusal fallbacks (<c>fallbacks: "default"</c>) on models that support
    /// them, so a safety decline is retried on a fallback model inside the same call.
    /// </summary>
    public bool EnableRefusalFallbacks { get; set; } = true;

    /// <summary>Optional <c>output_config.effort</c> (low, medium, high, xhigh, max). Null uses the model default.</summary>
    public string? Effort { get; set; }
}

public sealed class MockProviderOptions
{
    /// <summary>Scales every simulated delay; 0 disables delays (tests), 1 is realistic.</summary>
    public double LatencyMultiplier { get; set; } = 1.0;

    public int MinLatencyMs { get; set; } = 400;

    public int MaxLatencyMs { get; set; } = 6_000;

    /// <summary>Probability that the Critic requests a revision on a task's first review.</summary>
    public double CriticRejectionRate { get; set; } = 0.35;

    /// <summary>Probability that a task never satisfies the Critic, which exercises the circuit breaker.</summary>
    public double StubbornTaskRate { get; set; } = 0.1;

    /// <summary>Probability that a first attempt returns truncated JSON, which exercises the repair loop.</summary>
    public double MalformedResponseRate { get; set; } = 0.03;

    /// <summary>Optional seed; with a fixed seed the same workflow produces the same behaviour.</summary>
    public int Seed { get; set; } = 1337;
}

namespace AgentOrchestrator.Infrastructure.Llm.Mock;

/// <summary>Approximates token counts (~4 characters per token) for simulated usage telemetry.</summary>
internal static class TokenEstimator
{
    public static int Estimate(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (int)Math.Ceiling(text.Length / 4.0));
}

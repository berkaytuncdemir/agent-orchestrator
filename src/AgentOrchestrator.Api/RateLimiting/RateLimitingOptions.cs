namespace AgentOrchestrator.Api.RateLimiting;

/// <summary>Configuration section <c>RateLimiting</c>. Limits apply per authenticated user (per IP when anonymous).</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public bool Enabled { get; set; } = true;

    /// <summary>General REST budget per caller.</summary>
    public int ApiPermitsPerMinute { get; set; } = 300;

    /// <summary>
    /// New workflows per caller (sliding window). Each workflow fans out into many LLM calls, so
    /// this is the lever that caps cost.
    /// </summary>
    public int WorkflowCreatesPerMinute { get; set; } = 10;

    /// <summary>Token issuance per client IP.</summary>
    public int AuthPermitsPerMinute { get; set; } = 20;
}

/// <summary>Rate limiter policy names.</summary>
public static class RateLimitPolicies
{
    public const string Api = "api";
    public const string WorkflowCreate = "workflow-create";
    public const string Auth = "auth";
}

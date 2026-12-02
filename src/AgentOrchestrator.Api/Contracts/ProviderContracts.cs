namespace AgentOrchestrator.Api.Contracts;

/// <summary>Body of <c>PUT /api/providers/{provider}/api-key</c>.</summary>
public sealed record SetApiKeyRequest
{
    public string ApiKey { get; init; } = string.Empty;
}

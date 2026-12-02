using System.Net.Mime;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Infrastructure.Llm;

/// <summary>
/// Anthropic Messages API client over raw HTTP. Structured outputs use
/// <c>output_config.format = { type: "json_schema", schema }</c>. Sampling parameters are not sent
/// (API version 2026-10-21 rejects them); refusals are surfaced as non-transient errors.
/// </summary>
public sealed class AnthropicProvider : HttpLlmProviderBase, ILlmProvider
{
    internal const string FallbackBeta = "server-side-fallback-2026-07-01";

    // Models that accept the server-side "fallbacks" parameter.
    private static readonly string[] FallbackModels =
    {
        "claude-fable-5-2",
        "claude-fable-5-1",
        "claude-opus-5-5",
        "claude-opus-5",
        "claude-sonnet-5-5",
    };

    private readonly ILlmCredentialStore _credentials;
    private readonly AnthropicProviderOptions _options;

    public AnthropicProvider(
        HttpClient httpClient,
        ILlmCredentialStore credentials,
        IOptions<LlmOptions> options,
        TimeProvider timeProvider,
        ILogger<AnthropicProvider> logger)
        : base(httpClient, timeProvider, logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _credentials = credentials;
        _options = options.Value.Anthropic;
    }

    public override LlmProviderKind Kind => LlmProviderKind.Anthropic;

    protected override int MaxRetries => _options.MaxRetries;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var apiKey = _credentials.GetApiKey(Kind) ?? throw MissingApiKey("Llm:Anthropic:ApiKey");
        var useFallbacks = _options.EnableRefusalFallbacks && SupportsFallbacks(request.Model);
        var payload = BuildPayload(request, _options.Effort, useFallbacks).ToJsonString();
        var started = TimeProvider.GetTimestamp();

        using var document = await SendAsync(
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
                {
                    Content = new StringContent(payload, Encoding.UTF8, MediaTypeNames.Application.Json),
                };
                message.Headers.Add("x-api-key", apiKey);
                message.Headers.Add("anthropic-version", _options.ApiVersion);
                if (useFallbacks)
                {
                    message.Headers.Add("anthropic-beta", FallbackBeta);
                }

                return message;
            },
            cancellationToken).ConfigureAwait(false);

        return ParseResponse(document.RootElement, request.Model, TimeProvider.GetElapsedTime(started));
    }

    internal static bool SupportsFallbacks(string model) =>
        FallbackModels.Any(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase));

    internal static JsonObject BuildPayload(LlmRequest request, string? effort, bool useFallbacks)
    {
        var messages = new JsonArray();
        foreach (var message in request.Messages)
        {
            messages.Add(new JsonObject
            {
                ["role"] = message.Role == LlmChatRole.Assistant ? "assistant" : "user",
                ["content"] = message.Content,
            });
        }

        var payload = new JsonObject
        {
            ["model"] = request.Model,
            ["max_tokens"] = request.MaxOutputTokens,
            ["system"] = request.SystemPrompt,
            ["messages"] = messages,
        };

        var outputConfig = new JsonObject();
        if (request.ResponseSchema is { } schema)
        {
            outputConfig["format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["schema"] = JsonNode.Parse(schema.JsonSchema),
            };
        }

        if (!string.IsNullOrWhiteSpace(effort))
        {
            outputConfig["effort"] = effort;
        }

        if (outputConfig.Count > 0)
        {
            payload["output_config"] = outputConfig;
        }

        if (useFallbacks)
        {
            payload["fallbacks"] = "default";
        }

        return payload;
    }

    internal LlmResponse ParseResponse(JsonElement root, string requestedModel, TimeSpan latency)
    {
        var stopReason = root.TryGetProperty("stop_reason", out var stop) && stop.ValueKind == JsonValueKind.String
            ? stop.GetString() ?? "unknown"
            : "unknown";

        if (stopReason == "refusal")
        {
            var category = root.TryGetProperty("stop_details", out var details)
                && details.ValueKind == JsonValueKind.Object
                && details.TryGetProperty("category", out var categoryElement)
                && categoryElement.ValueKind == JsonValueKind.String
                    ? categoryElement.GetString()
                    : null;
            throw new LlmProviderException(
                Kind,
                category is null ? "Anthropic declined the request (refusal)." : $"Anthropic declined the request (refusal, category '{category}').",
                isTransient: false);
        }

        var text = new StringBuilder();
        if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in content.EnumerateArray())
            {
                if (block.TryGetProperty("type", out var type) && type.GetString() == "text" && block.TryGetProperty("text", out var blockText))
                {
                    text.Append(blockText.GetString());
                }
            }
        }

        var (promptTokens, completionTokens) = (0, 0);
        if (root.TryGetProperty("usage", out var usage))
        {
            promptTokens = ReadInt(usage, "input_tokens") + ReadInt(usage, "cache_creation_input_tokens") + ReadInt(usage, "cache_read_input_tokens");
            completionTokens = ReadInt(usage, "output_tokens");
        }

        var model = root.TryGetProperty("model", out var modelElement) ? modelElement.GetString() ?? requestedModel : requestedModel;
        return new LlmResponse(text.ToString(), model, Kind, promptTokens, completionTokens, stopReason, latency);
    }

    private static int ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
}

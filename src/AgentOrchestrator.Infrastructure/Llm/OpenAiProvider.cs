using System.Net.Http.Headers;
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
/// OpenAI Chat Completions client over raw HTTP. Structured outputs use
/// <c>response_format: { type: "json_schema", json_schema: { strict: true, ... } }</c>.
/// </summary>
public sealed class OpenAiProvider : HttpLlmProviderBase, ILlmProvider
{
    private readonly ILlmCredentialStore _credentials;
    private readonly OpenAiProviderOptions _options;

    public OpenAiProvider(
        HttpClient httpClient,
        ILlmCredentialStore credentials,
        IOptions<LlmOptions> options,
        TimeProvider timeProvider,
        ILogger<OpenAiProvider> logger)
        : base(httpClient, timeProvider, logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _credentials = credentials;
        _options = options.Value.OpenAI;
    }

    public override LlmProviderKind Kind => LlmProviderKind.OpenAI;

    protected override int MaxRetries => _options.MaxRetries;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var apiKey = _credentials.GetApiKey(Kind) ?? throw MissingApiKey("Llm:OpenAI:ApiKey");
        var payload = BuildPayload(request).ToJsonString();
        var started = TimeProvider.GetTimestamp();

        using var document = await SendAsync(
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
                {
                    Content = new StringContent(payload, Encoding.UTF8, MediaTypeNames.Application.Json),
                };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                return message;
            },
            cancellationToken).ConfigureAwait(false);

        return ParseResponse(document.RootElement, request.Model, TimeProvider.GetElapsedTime(started));
    }

    internal static JsonObject BuildPayload(LlmRequest request)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt } };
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
            ["messages"] = messages,
            ["max_completion_tokens"] = request.MaxOutputTokens,
        };

        if (request.Temperature is { } temperature)
        {
            payload["temperature"] = temperature;
        }

        if (request.ResponseSchema is { } schema)
        {
            payload["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = schema.Name,
                    ["description"] = schema.Description,
                    ["strict"] = true,
                    ["schema"] = JsonNode.Parse(schema.JsonSchema),
                },
            };
        }

        return payload;
    }

    internal LlmResponse ParseResponse(JsonElement root, string requestedModel, TimeSpan latency)
    {
        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            throw new LlmProviderException(Kind, "OpenAI response contained no choices.", isTransient: true);
        }

        var choice = choices[0];
        var message = choice.GetProperty("message");
        if (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String)
        {
            throw new LlmProviderException(Kind, $"OpenAI refused the request: {refusal.GetString()}", isTransient: false);
        }

        var content = message.TryGetProperty("content", out var contentElement) && contentElement.ValueKind == JsonValueKind.String
            ? contentElement.GetString() ?? string.Empty
            : string.Empty;

        var finishReason = choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String
            ? finish.GetString() ?? "unknown"
            : "unknown";

        var (promptTokens, completionTokens) = (0, 0);
        if (root.TryGetProperty("usage", out var usage))
        {
            promptTokens = usage.TryGetProperty("prompt_tokens", out var p) ? p.GetInt32() : 0;
            completionTokens = usage.TryGetProperty("completion_tokens", out var c) ? c.GetInt32() : 0;
        }

        var model = root.TryGetProperty("model", out var modelElement) ? modelElement.GetString() ?? requestedModel : requestedModel;
        return new LlmResponse(content, model, Kind, promptTokens, completionTokens, finishReason, latency);
    }
}

using System.Net;
using System.Text.Json;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Infrastructure.Llm;
using AgentOrchestrator.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.UnitTests.Infrastructure;

public class LlmProviderTests
{
    private static LlmRequest Request(string model, double? temperature = null) => new()
    {
        Model = model,
        SystemPrompt = "You are a test.",
        Messages = new[] { new LlmChatMessage(LlmChatRole.User, "Plan it.") },
        ResponseSchema = ReviewOutput.Schema,
        MaxOutputTokens = 1_000,
        Temperature = temperature,
        Context = new LlmRequestContext(Guid.NewGuid(), Guid.NewGuid(), AgentRole.Critic, LlmPurpose.Review, "goal", "task", 1, 1),
    };

    private static (OpenAiProvider Provider, StubHttpMessageHandler Handler, InMemoryLlmCredentialStore Keys) OpenAi(string? key = "sk-test-0123456789abcdef")
    {
        var options = Options.Create(new LlmOptions { OpenAI = { ApiKey = key, MaxRetries = 1 } });
        var handler = new StubHttpMessageHandler();
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.openai.test/v1/") };
        var keys = new InMemoryLlmCredentialStore(options);
        return (new OpenAiProvider(client, keys, options, TimeProvider.System, NullLogger<OpenAiProvider>.Instance), handler, keys);
    }

    private static (AnthropicProvider Provider, StubHttpMessageHandler Handler) Anthropic()
    {
        var options = Options.Create(new LlmOptions { Anthropic = { ApiKey = "sk-ant-test-0123456789", MaxRetries = 0 } });
        var handler = new StubHttpMessageHandler();
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.anthropic.test/") };
        return (new AnthropicProvider(client, new InMemoryLlmCredentialStore(options), options, TimeProvider.System, NullLogger<AnthropicProvider>.Instance), handler);
    }

    [Fact]
    public async Task OpenAi_sends_strict_json_schema_and_parses_usage()
    {
        var (provider, handler, _) = OpenAi();
        handler.Respond(HttpStatusCode.OK, """
            {"model":"gpt-4o-mini-2024","choices":[{"message":{"role":"assistant","content":"{\"ok\":true}"},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":120,"completion_tokens":30}}
            """);

        var response = await provider.CompleteAsync(Request("gpt-4o-mini", 0.2), CancellationToken.None);

        Assert.Equal("{\"ok\":true}", response.Content);
        Assert.Equal((120, 30), (response.PromptTokens, response.CompletionTokens));
        Assert.Equal("gpt-4o-mini-2024", response.Model);

        var (request, body) = handler.Requests.Single();
        Assert.Equal("https://api.openai.test/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        using var json = JsonDocument.Parse(body);
        var format = json.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
        Assert.Equal("review_result", format.GetProperty("json_schema").GetProperty("name").GetString());
        Assert.Equal("system", json.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal(0.2, json.RootElement.GetProperty("temperature").GetDouble());
    }

    [Fact]
    public async Task OpenAi_without_key_fails_with_actionable_message()
    {
        var (provider, handler, _) = OpenAi(key: null);

        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => provider.CompleteAsync(Request("gpt-4o-mini"), CancellationToken.None));

        Assert.False(ex.IsTransient);
        Assert.Contains("Llm__OpenAI__ApiKey", ex.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task OpenAi_retries_transient_errors_then_succeeds()
    {
        var (provider, handler, _) = OpenAi();
        handler.Respond(HttpStatusCode.TooManyRequests, """{"error":{"message":"slow down"}}""")
               .Respond(HttpStatusCode.OK, """{"choices":[{"message":{"content":"{}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1}}""");

        var response = await provider.CompleteAsync(Request("gpt-4o-mini"), CancellationToken.None);

        Assert.Equal("{}", response.Content);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task OpenAi_maps_authentication_errors_without_retrying()
    {
        var (provider, handler, _) = OpenAi();
        handler.Respond(HttpStatusCode.Unauthorized, """{"error":{"message":"Incorrect API key provided"}}""");

        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => provider.CompleteAsync(Request("gpt-4o-mini"), CancellationToken.None));

        Assert.False(ex.IsTransient);
        Assert.Contains("Incorrect API key provided", ex.Message, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Anthropic_sends_output_config_and_fallbacks_without_sampling_parameters()
    {
        var (provider, handler) = Anthropic();
        handler.Respond(HttpStatusCode.OK, """
            {"model":"claude-opus-5-5","stop_reason":"end_turn",
             "content":[{"type":"thinking","thinking":""},{"type":"text","text":"{\"a\":"},{"type":"text","text":"1}"}],
             "usage":{"input_tokens":200,"output_tokens":50,"cache_read_input_tokens":10}}
            """);

        var response = await provider.CompleteAsync(Request("claude-opus-5-5", temperature: 0.3), CancellationToken.None);

        Assert.Equal("{\"a\":1}", response.Content);
        Assert.Equal((210, 50), (response.PromptTokens, response.CompletionTokens));

        var (request, body) = handler.Requests.Single();
        Assert.Equal("https://api.anthropic.test/v1/messages", request.RequestUri!.ToString());
        Assert.Equal("2026-10-21", request.Headers.GetValues("anthropic-version").Single());
        Assert.Equal(AnthropicProvider.FallbackBeta, request.Headers.GetValues("anthropic-beta").Single());
        Assert.True(request.Headers.Contains("x-api-key"));

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal("json_schema", root.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("object", root.GetProperty("output_config").GetProperty("format").GetProperty("schema").GetProperty("type").GetString());
        Assert.Equal("default", root.GetProperty("fallbacks").GetString());
        Assert.Equal("You are a test.", root.GetProperty("system").GetString());
        Assert.False(root.TryGetProperty("temperature", out _));
    }

    [Fact]
    public async Task Anthropic_omits_fallbacks_for_models_without_support()
    {
        var (provider, handler) = Anthropic();
        handler.Respond(HttpStatusCode.OK, """{"stop_reason":"end_turn","content":[{"type":"text","text":"{}"}],"usage":{"input_tokens":1,"output_tokens":1}}""");

        await provider.CompleteAsync(Request("claude-haiku-5-5"), CancellationToken.None);

        var (request, body) = handler.Requests.Single();
        Assert.False(request.Headers.Contains("anthropic-beta"));
        Assert.DoesNotContain("fallbacks", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anthropic_surfaces_refusals_as_non_transient_errors()
    {
        var (provider, handler) = Anthropic();
        handler.Respond(HttpStatusCode.OK, """{"stop_reason":"refusal","stop_details":{"type":"refusal","category":"cyber"},"content":[]}""");

        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => provider.CompleteAsync(Request("claude-opus-5-5"), CancellationToken.None));

        Assert.False(ex.IsTransient);
        Assert.Contains("cyber", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_falls_back_to_mock_until_a_key_is_set()
    {
        var options = Options.Create(new LlmOptions());
        var keys = new InMemoryLlmCredentialStore(options);
        var (openAi, _, _) = OpenAi(key: null);
        var resolver = new LlmProviderResolver(new ILlmProvider[] { openAi }, keys);

        Assert.Equal(LlmProviderKind.Mock, resolver.ResolveEffectiveKind(LlmProviderKind.OpenAI));
        keys.SetApiKey(LlmProviderKind.OpenAI, "sk-test-0123456789abcdef");
        Assert.Equal(LlmProviderKind.OpenAI, resolver.ResolveEffectiveKind(LlmProviderKind.OpenAI));
        Assert.Equal(LlmProviderKind.Mock, resolver.ResolveEffectiveKind(LlmProviderKind.Anthropic));
    }
}

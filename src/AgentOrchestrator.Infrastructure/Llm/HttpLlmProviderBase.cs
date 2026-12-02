using System.Net;
using System.Text.Json;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace AgentOrchestrator.Infrastructure.Llm;

/// <summary>
/// Shared HTTP plumbing for real providers: bounded retries with exponential back-off for transient
/// failures (429, 5xx, 529 overloaded, network errors, timeouts), <c>Retry-After</c> support and
/// mapping of error bodies to <see cref="LlmProviderException"/>.
/// </summary>
public abstract class HttpLlmProviderBase
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(20);

    protected HttpLlmProviderBase(HttpClient httpClient, TimeProvider timeProvider, ILogger logger)
    {
        HttpClient = httpClient;
        TimeProvider = timeProvider;
        Logger = logger;
    }

    public abstract LlmProviderKind Kind { get; }

    protected HttpClient HttpClient { get; }

    protected TimeProvider TimeProvider { get; }

    protected ILogger Logger { get; }

    protected abstract int MaxRetries { get; }

    /// <summary>Sends a request built by <paramref name="createRequest"/> and returns the parsed JSON body.</summary>
    protected async Task<JsonDocument> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(createRequest);
        for (var attempt = 0; ; attempt++)
        {
            using var request = createRequest();
            HttpResponseMessage response;
            try
            {
                response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                if (attempt < MaxRetries)
                {
                    await BackoffAsync(attempt, null, $"network error: {ex.Message}", cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw new LlmProviderException(Kind, $"{Kind} request failed: {ex.Message}", isTransient: true, ex);
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    try
                    {
                        return JsonDocument.Parse(body);
                    }
                    catch (JsonException ex)
                    {
                        throw new LlmProviderException(Kind, $"{Kind} returned a response that is not JSON.", isTransient: false, ex);
                    }
                }

                var transient = IsTransient(response.StatusCode);
                var message = DescribeError(response.StatusCode, body);
                if (transient && attempt < MaxRetries)
                {
                    await BackoffAsync(attempt, response.Headers.RetryAfter?.Delta, message, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw new LlmProviderException(Kind, message, transient);
            }
        }
    }

    protected LlmProviderException MissingApiKey(string configurationKey) =>
        new(
            Kind,
            $"{Kind} API key is not configured. Set '{configurationKey}' (environment variable '{configurationKey.Replace(":", "__", StringComparison.Ordinal)}') " +
            $"or call PUT /api/providers/{Kind}/api-key, or start the workflow in Mock mode.",
            isTransient: false);

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or HttpStatusCode.Conflict
        || (int)status >= 500;

    private string DescribeError(HttpStatusCode status, string body)
    {
        var detail = TryReadErrorMessage(body) ?? (body.Length > 300 ? body[..300] : body);
        return status switch
        {
            HttpStatusCode.Unauthorized => $"{Kind} rejected the API key (401): {detail}",
            HttpStatusCode.Forbidden => $"{Kind} denied access (403): {detail}",
            HttpStatusCode.NotFound => $"{Kind} endpoint or model not found (404): {detail}",
            HttpStatusCode.TooManyRequests => $"{Kind} rate limit reached (429): {detail}",
            HttpStatusCode.BadRequest => $"{Kind} rejected the request (400): {detail}",
            _ => $"{Kind} returned HTTP {(int)status}: {detail}",
        };
    }

    private static string? TryReadErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message))
                {
                    return message.GetString();
                }

                if (error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private async Task BackoffAsync(int attempt, TimeSpan? retryAfter, string reason, CancellationToken cancellationToken)
    {
        var exponential = TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt) + Random.Shared.Next(0, 250));
        var delay = retryAfter is { } hinted && hinted > TimeSpan.Zero ? hinted : exponential;
        if (delay > MaxBackoff)
        {
            delay = MaxBackoff;
        }

        Logger.LogWarning("{Provider} transient failure ({Reason}); retry {Attempt}/{MaxRetries} in {Delay}", Kind, reason, attempt + 1, MaxRetries, delay);
        await Task.Delay(delay, TimeProvider, cancellationToken).ConfigureAwait(false);
    }
}

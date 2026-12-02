using System.Diagnostics;
using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.Pricing;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application.Agents;

/// <summary>Everything needed for one structured agent call.</summary>
public sealed record AgentInvocation(
    AgentRuntime Runtime,
    string SystemPrompt,
    string UserPrompt,
    LlmRequestContext Context);

/// <summary>
/// Calls the model with a JSON schema, validates the answer and — if it does not validate —
/// feeds the errors back to the model for a bounded number of repair attempts. Token usage and
/// latency are accumulated across attempts so telemetry reflects the real cost.
/// </summary>
public sealed class StructuredLlmInvoker
{
    private readonly ILlmProviderResolver _providers;
    private readonly IModelPricingCatalog _pricing;
    private readonly OrchestratorOptions _options;
    private readonly ILogger<StructuredLlmInvoker> _logger;

    public StructuredLlmInvoker(
        ILlmProviderResolver providers,
        IModelPricingCatalog pricing,
        IOptions<OrchestratorOptions> options,
        ILogger<StructuredLlmInvoker> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _providers = providers;
        _pricing = pricing;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<AgentResult<T>> InvokeAsync<T>(AgentInvocation invocation, CancellationToken cancellationToken)
        where T : class, IStructuredOutput
    {
        ArgumentNullException.ThrowIfNull(invocation);
        var provider = _providers.Get(invocation.Runtime.Provider);
        var validation = new StructuredOutputValidationContext(_options.MaxPlanTasks);
        var conversation = new List<LlmChatMessage> { new(LlmChatRole.User, invocation.UserPrompt) };
        var usage = TokenUsage.Zero;
        var stopwatch = Stopwatch.StartNew();
        var maxAttempts = 1 + _options.MaxStructuredOutputRetries;
        IReadOnlyList<string> lastErrors = Array.Empty<string>();
        var lastContent = string.Empty;
        var model = invocation.Runtime.Model;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = new LlmRequest
            {
                Model = invocation.Runtime.Model,
                SystemPrompt = invocation.SystemPrompt,
                Messages = conversation.ToArray(),
                ResponseSchema = T.Schema,
                MaxOutputTokens = _options.MaxOutputTokens,
                Temperature = _options.Temperature,
                Context = invocation.Context with { Attempt = attempt },
            };

            var response = await provider.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
            model = response.Model;
            lastContent = response.Content;
            usage += _pricing.Estimate(response.Model, response.PromptTokens, response.CompletionTokens);

            var parsed = StructuredOutputParser.Parse<T>(response.Content, validation);
            if (parsed.IsSuccess)
            {
                stopwatch.Stop();
                return new AgentResult<T>(parsed.Value!, parsed.NormalizedJson!, usage, stopwatch.ElapsedMilliseconds, model, attempt);
            }

            lastErrors = parsed.Errors;
            _logger.LogWarning(
                "{Role} returned invalid {Schema} output on attempt {Attempt}/{MaxAttempts} for workflow {WorkflowRunId}: {Errors}",
                invocation.Context.Role,
                T.Schema.Name,
                attempt,
                maxAttempts,
                invocation.Context.WorkflowRunId,
                string.Join("; ", parsed.Errors));

            conversation.Add(new LlmChatMessage(LlmChatRole.Assistant, response.Content));
            conversation.Add(new LlmChatMessage(LlmChatRole.User, PromptLibrary.RepairPrompt(parsed.Errors)));
        }

        throw new StructuredOutputException(invocation.Context.Role, T.Schema.Name, lastErrors, lastContent);
    }
}

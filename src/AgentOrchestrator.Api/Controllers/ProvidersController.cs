using AgentOrchestrator.Api.Contracts;
using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Application.Workflows;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Infrastructure.Llm;
using Microsoft.AspNetCore.Mvc;

namespace AgentOrchestrator.Api.Controllers;

/// <summary>
/// LLM provider status and runtime API keys. Keys are held in memory only and are never returned.
/// </summary>
[ApiController]
[Route("api/providers")]
[Produces("application/json")]
public sealed class ProvidersController : ControllerBase
{
    private readonly IWorkflowService _workflows;
    private readonly ILlmCredentialStore _credentials;

    public ProvidersController(IWorkflowService workflows, ILlmCredentialStore credentials)
    {
        _workflows = workflows;
        _credentials = credentials;
    }

    /// <summary>Which providers are usable right now and their default models.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<LlmProviderStatusDto>>(StatusCodes.Status200OK)]
    public IReadOnlyList<LlmProviderStatusDto> List() => _workflows.GetProviders();

    /// <summary>Sets the API key for a real provider (OpenAI or Anthropic) for this server process.</summary>
    [HttpPut("{provider}/api-key")]
    [ProducesResponseType<IReadOnlyList<LlmProviderStatusDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public IReadOnlyList<LlmProviderStatusDto> SetApiKey(LlmProviderKind provider, [FromBody] SetApiKeyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>();
        if (provider == LlmProviderKind.Mock)
        {
            errors[nameof(provider)] = new[] { "The Mock provider does not use an API key." };
        }

        if (string.IsNullOrWhiteSpace(request.ApiKey) || request.ApiKey.Trim().Length < 20 || request.ApiKey.Length > 512)
        {
            errors[nameof(request.ApiKey)] = new[] { "ApiKey must be between 20 and 512 characters." };
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        _credentials.SetApiKey(provider, request.ApiKey);
        return _workflows.GetProviders();
    }

    /// <summary>Removes a runtime API key; new workflows for that provider fall back to simulation.</summary>
    [HttpDelete("{provider}/api-key")]
    [ProducesResponseType<IReadOnlyList<LlmProviderStatusDto>>(StatusCodes.Status200OK)]
    public IReadOnlyList<LlmProviderStatusDto> ClearApiKey(LlmProviderKind provider)
    {
        _credentials.ClearApiKey(provider);
        return _workflows.GetProviders();
    }
}

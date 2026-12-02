using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application.Agents;

public sealed class OrchestratorAgent : IOrchestratorAgent
{
    private readonly StructuredLlmInvoker _invoker;
    private readonly OrchestratorOptions _options;

    public OrchestratorAgent(StructuredLlmInvoker invoker, IOptions<OrchestratorOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _invoker = invoker;
        _options = options.Value;
    }

    public Task<AgentResult<ExecutionPlanOutput>> PlanAsync(PlanningContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var invocation = new AgentInvocation(
            context.Runtime,
            PromptLibrary.OrchestratorPlanning(_options.MaxPlanTasks),
            PromptLibrary.PlanningUserPrompt(context.Goal, _options.MaxPlanTasks),
            new LlmRequestContext(context.WorkflowRunId, context.StepId, AgentRole.Orchestrator, LlmPurpose.Plan, context.Goal, null, 1, 1));

        return _invoker.InvokeAsync<ExecutionPlanOutput>(invocation, cancellationToken);
    }

    public Task<AgentResult<FinalReportOutput>> SynthesizeAsync(SynthesisContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var invocation = new AgentInvocation(
            context.Runtime,
            PromptLibrary.OrchestratorSynthesis,
            PromptLibrary.SynthesisUserPrompt(context, _options.MaxContextCharactersPerDependency),
            new LlmRequestContext(context.WorkflowRunId, context.StepId, AgentRole.Orchestrator, LlmPurpose.Synthesize, context.Goal, null, 1, 1));

        return _invoker.InvokeAsync<FinalReportOutput>(invocation, cancellationToken);
    }
}

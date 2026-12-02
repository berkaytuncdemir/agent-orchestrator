using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Agents;

public sealed class CriticAgent : ICriticAgent
{
    private readonly StructuredLlmInvoker _invoker;

    public CriticAgent(StructuredLlmInvoker invoker)
    {
        _invoker = invoker;
    }

    public Task<AgentResult<ReviewOutput>> ReviewAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var invocation = new AgentInvocation(
            context.Runtime,
            PromptLibrary.Critic,
            PromptLibrary.ReviewUserPrompt(context),
            new LlmRequestContext(context.WorkflowRunId, context.ReviewStepId, AgentRole.Critic, LlmPurpose.Review, context.Goal, context.TaskTitle, context.Iteration, 1));

        return _invoker.InvokeAsync<ReviewOutput>(invocation, cancellationToken);
    }
}

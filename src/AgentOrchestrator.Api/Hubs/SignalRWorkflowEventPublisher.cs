using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Application.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace AgentOrchestrator.Api.Hubs;

/// <summary>
/// Sends every event to the workflow's group. Lifecycle events (created, status changes,
/// approval requests) also go to the global feed so list views stay current without
/// receiving every log line.
/// </summary>
public sealed class SignalRWorkflowEventPublisher : IWorkflowEventPublisher
{
    private readonly IHubContext<WorkflowHub, IWorkflowClient> _hub;

    public SignalRWorkflowEventPublisher(IHubContext<WorkflowHub, IWorkflowClient> hub)
    {
        _hub = hub;
    }

    public async Task PublishAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowEvent);
        await _hub.Clients.Group(WorkflowHub.GroupFor(workflowEvent.WorkflowRunId)).WorkflowEvent(workflowEvent).ConfigureAwait(false);

        if (workflowEvent is WorkflowCreatedEvent or WorkflowStatusChangedEvent or ApprovalRequestedEvent or ApprovalResolvedEvent)
        {
            await _hub.Clients.Group(WorkflowHub.AllWorkflowsGroup).WorkflowEvent(workflowEvent).ConfigureAwait(false);
        }
    }
}

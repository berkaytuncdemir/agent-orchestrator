using AgentOrchestrator.Application.Realtime;

namespace AgentOrchestrator.Application.Abstractions.Messaging;

/// <summary>Pushes real-time workflow events to connected clients (SignalR in the API layer).</summary>
public interface IWorkflowEventPublisher
{
    Task PublishAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken);
}

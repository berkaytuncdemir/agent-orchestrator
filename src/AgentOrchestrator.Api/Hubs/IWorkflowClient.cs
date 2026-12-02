using AgentOrchestrator.Application.Realtime;

namespace AgentOrchestrator.Api.Hubs;

/// <summary>Strongly typed client contract: the frontend handles a single <c>WorkflowEvent</c> method.</summary>
public interface IWorkflowClient
{
    Task WorkflowEvent(WorkflowEvent workflowEvent);
}

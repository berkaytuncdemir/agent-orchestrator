namespace AgentOrchestrator.Application.Orchestration;

/// <summary>Executes one workflow end to end. Called by the background worker for each dequeued id.</summary>
public interface IWorkflowEngine
{
    Task ExecuteAsync(Guid workflowRunId, CancellationToken cancellationToken);
}

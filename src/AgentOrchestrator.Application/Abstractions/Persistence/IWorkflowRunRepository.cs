using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Abstractions.Persistence;

/// <summary>Persistence port for the <see cref="WorkflowRun"/> aggregate.</summary>
public interface IWorkflowRunRepository
{
    Task AddAsync(WorkflowRun run, CancellationToken cancellationToken);

    /// <summary>Loads the full aggregate (steps and messages) tracked for modification.</summary>
    Task<WorkflowRun?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Loads runs with their steps (without messages), newest first.</summary>
    Task<(IReadOnlyList<WorkflowRun> Items, int TotalCount)> ListAsync(
        int page,
        int pageSize,
        WorkflowStatus? status,
        CancellationToken cancellationToken);

    /// <summary>Messages of a run with a sequence greater than <paramref name="afterSequence"/>, ascending.</summary>
    Task<IReadOnlyList<AgentMessage>> GetMessagesAsync(
        Guid workflowRunId,
        long afterSequence,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Ids of runs that are not in a terminal state (used for crash recovery).</summary>
    Task<IReadOnlyList<Guid>> ListNonTerminalIdsAsync(CancellationToken cancellationToken);
}

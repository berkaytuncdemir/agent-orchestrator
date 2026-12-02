using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Application.Workflows.Requests;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.Application.Workflows;

/// <summary>Use cases exposed to the API layer.</summary>
public interface IWorkflowService
{
    Task<WorkflowDetailDto> CreateAsync(CreateWorkflowRequest request, CancellationToken cancellationToken);

    Task<WorkflowDetailDto> GetAsync(Guid workflowRunId, CancellationToken cancellationToken);

    Task<PagedResult<WorkflowSummaryDto>> ListAsync(int page, int pageSize, WorkflowStatus? status, CancellationToken cancellationToken);

    Task<IReadOnlyList<AgentMessageDto>> GetMessagesAsync(Guid workflowRunId, long afterSequence, int limit, CancellationToken cancellationToken);

    Task<WorkflowMetricsDto> GetMetricsAsync(Guid workflowRunId, CancellationToken cancellationToken);

    Task SubmitApprovalAsync(Guid workflowRunId, SubmitApprovalRequest request, CancellationToken cancellationToken);

    Task CancelAsync(Guid workflowRunId, CancelWorkflowRequest request, CancellationToken cancellationToken);

    IReadOnlyList<LlmProviderStatusDto> GetProviders();

    /// <summary>
    /// Run at start-up: re-queues runs that never started and fails runs that were interrupted
    /// mid-execution by a restart (their in-memory approval checkpoints are gone).
    /// </summary>
    Task<int> RecoverInterruptedAsync(CancellationToken cancellationToken);
}

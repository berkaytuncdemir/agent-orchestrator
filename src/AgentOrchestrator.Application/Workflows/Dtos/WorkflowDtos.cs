using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Application.Workflows.Dtos;

public sealed record TokenUsageDto(int PromptTokens, int CompletionTokens, int TotalTokens, decimal EstimatedCostUsd)
{
    public static TokenUsageDto From(TokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return new TokenUsageDto(usage.PromptTokens, usage.CompletionTokens, usage.TotalTokens, usage.EstimatedCostUsd);
    }
}

public sealed record ExecutionPolicyDto(
    int MaxRevisions,
    bool RequireApprovalForArchitecture,
    CircuitBreakerAction CircuitBreakerAction,
    int MaxHumanRevisions);

public sealed record WorkflowSummaryDto(
    Guid Id,
    string Title,
    WorkflowStatus Status,
    LlmProviderKind Provider,
    string Model,
    int TaskCount,
    int CompletedTaskCount,
    TokenUsageDto TotalUsage,
    long TotalLatencyMs,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    string? CreatedBy);

public sealed record WorkflowDetailDto(
    Guid Id,
    string Title,
    string Goal,
    WorkflowStatus Status,
    LlmProviderKind Provider,
    string Model,
    ExecutionPolicyDto Policy,
    IReadOnlyList<AgentStepDto> Steps,
    Guid? PendingApprovalStepId,
    string? FinalOutput,
    string? FailureReason,
    TokenUsageDto TotalUsage,
    long TotalLatencyMs,
    long LastMessageSequence,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    string? CreatedBy);

public sealed record AgentStepDto(
    Guid Id,
    int Sequence,
    AgentStepKind Kind,
    AgentRole Role,
    string Title,
    string Instruction,
    string? TaskKey,
    Guid? ParentStepId,
    int Iteration,
    IReadOnlyList<Guid> DependsOn,
    AgentStepStatus Status,
    bool RequiresHumanApproval,
    int RevisionCount,
    int MaxRevisions,
    int HumanRevisionCount,
    bool CircuitBreakerTripped,
    int AttemptCount,
    string? Output,
    string? LastFeedback,
    string? ErrorMessage,
    TokenUsageDto Usage,
    long TotalLatencyMs,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record AgentMessageDto(
    Guid Id,
    Guid WorkflowRunId,
    long Sequence,
    Guid? StepId,
    AgentRole From,
    AgentRole? To,
    MessageType Type,
    string Content,
    string? PayloadJson,
    TokenUsageDto Usage,
    long? LatencyMs,
    DateTime CreatedAtUtc);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record RoleMetricsDto(AgentRole Role, int Calls, TokenUsageDto Usage, long TotalLatencyMs, long AverageLatencyMs);

public sealed record StepMetricsDto(Guid StepId, string Title, AgentRole Role, AgentStepKind Kind, TokenUsageDto Usage, long LatencyMs);

/// <summary>Aggregated telemetry used by the token/cost charts.</summary>
public sealed record WorkflowMetricsDto(
    Guid WorkflowRunId,
    TokenUsageDto TotalUsage,
    long TotalLatencyMs,
    int TotalRevisions,
    int CircuitBreakerTrips,
    IReadOnlyList<RoleMetricsDto> ByRole,
    IReadOnlyList<StepMetricsDto> BySteps);

public sealed record LlmProviderStatusDto(LlmProviderKind Provider, bool Configured, string DefaultModel);

public static class WorkflowMappings
{
    public static WorkflowSummaryDto ToSummaryDto(this WorkflowRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var tasks = run.Steps.Where(s => s.Kind == AgentStepKind.Task).ToList();
        return new WorkflowSummaryDto(
            run.Id,
            run.Title,
            run.Status,
            run.Provider,
            run.Model,
            tasks.Count,
            tasks.Count(t => t.Status == AgentStepStatus.Completed),
            TokenUsageDto.From(run.TotalUsage),
            run.TotalLatencyMs,
            run.CreatedAtUtc,
            run.CompletedAtUtc,
            run.CreatedBy);
    }

    public static WorkflowDetailDto ToDetailDto(this WorkflowRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return new WorkflowDetailDto(
            run.Id,
            run.Title,
            run.Goal,
            run.Status,
            run.Provider,
            run.Model,
            new ExecutionPolicyDto(
                run.Policy.MaxRevisions,
                run.Policy.RequireApprovalForArchitecture,
                run.Policy.CircuitBreakerAction,
                run.Policy.MaxHumanRevisions),
            run.Steps.OrderBy(s => s.Sequence).Select(ToDto).ToList(),
            run.PendingApprovalStepId,
            run.FinalOutput,
            run.FailureReason,
            TokenUsageDto.From(run.TotalUsage),
            run.TotalLatencyMs,
            run.LastMessageSequence,
            run.CreatedAtUtc,
            run.StartedAtUtc,
            run.CompletedAtUtc,
            run.CreatedBy);
    }

    public static AgentStepDto ToDto(this AgentStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return new AgentStepDto(
            step.Id,
            step.Sequence,
            step.Kind,
            step.Role,
            step.Title,
            step.Instruction,
            step.TaskKey,
            step.ParentStepId,
            step.Iteration,
            step.DependsOn.ToArray(),
            step.Status,
            step.RequiresHumanApproval,
            step.RevisionCount,
            step.MaxRevisions,
            step.HumanRevisionCount,
            step.CircuitBreakerTripped,
            step.AttemptCount,
            step.Output,
            step.LastFeedback,
            step.ErrorMessage,
            TokenUsageDto.From(step.Usage),
            step.TotalLatencyMs,
            step.CreatedAtUtc,
            step.StartedAtUtc,
            step.CompletedAtUtc);
    }

    public static AgentMessageDto ToDto(this AgentMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new AgentMessageDto(
            message.Id,
            message.WorkflowRunId,
            message.Sequence,
            message.AgentStepId,
            message.FromRole,
            message.ToRole,
            message.Type,
            message.Content,
            message.PayloadJson,
            TokenUsageDto.From(message.Usage),
            message.LatencyMs,
            message.CreatedAtUtc);
    }

    public static WorkflowMetricsDto ToMetricsDto(this WorkflowRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var stepsWithCalls = run.Steps.Where(s => s.Usage.TotalTokens > 0 || s.TotalLatencyMs > 0).ToList();

        var byRole = stepsWithCalls
            .GroupBy(s => s.Role)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var usage = g.Aggregate(TokenUsage.Zero, (acc, s) => acc + s.Usage);
                var calls = g.Sum(s => Math.Max(1, s.AttemptCount));
                var latency = g.Sum(s => s.TotalLatencyMs);
                return new RoleMetricsDto(g.Key, calls, TokenUsageDto.From(usage), latency, calls == 0 ? 0 : latency / calls);
            })
            .ToList();

        var bySteps = stepsWithCalls
            .OrderBy(s => s.Sequence)
            .Select(s => new StepMetricsDto(s.Id, s.Title, s.Role, s.Kind, TokenUsageDto.From(s.Usage), s.TotalLatencyMs))
            .ToList();

        return new WorkflowMetricsDto(
            run.Id,
            TokenUsageDto.From(run.TotalUsage),
            run.TotalLatencyMs,
            run.Steps.Sum(s => s.RevisionCount + s.HumanRevisionCount),
            run.Steps.Count(s => s.CircuitBreakerTripped),
            byRole,
            bySteps);
    }
}

using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Application.Workflows.Requests;

/// <summary>Starts a new workflow. Omitted fields fall back to configured defaults.</summary>
public sealed record CreateWorkflowRequest
{
    public string Goal { get; init; } = string.Empty;

    public LlmProviderKind? Provider { get; init; }

    public string? Model { get; init; }

    public int? MaxRevisions { get; init; }

    public bool? RequireApprovalForArchitecture { get; init; }

    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        var goal = Goal?.Trim() ?? string.Empty;
        if (goal.Length < WorkflowRun.MinGoalLength || goal.Length > WorkflowRun.MaxGoalLength)
        {
            errors[nameof(Goal)] = new[] { $"Goal must be between {WorkflowRun.MinGoalLength} and {WorkflowRun.MaxGoalLength} characters." };
        }

        if (Provider is { } provider && !Enum.IsDefined(provider))
        {
            errors[nameof(Provider)] = new[] { $"Unknown provider '{provider}'." };
        }

        if (Model is not null && (string.IsNullOrWhiteSpace(Model) || Model.Length > WorkflowRun.MaxModelLength))
        {
            errors[nameof(Model)] = new[] { $"Model must be 1-{WorkflowRun.MaxModelLength} characters when provided." };
        }

        if (MaxRevisions is < 0 or > ExecutionPolicy.AbsoluteMaxRevisions)
        {
            errors[nameof(MaxRevisions)] = new[] { $"MaxRevisions must be between 0 and {ExecutionPolicy.AbsoluteMaxRevisions}." };
        }

        return errors;
    }
}

/// <summary>A human decision at an approval checkpoint.</summary>
public sealed record SubmitApprovalRequest
{
    public Guid StepId { get; init; }

    public HumanDecision Decision { get; init; }

    public string? Feedback { get; init; }

    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (StepId == Guid.Empty)
        {
            errors[nameof(StepId)] = new[] { "StepId is required." };
        }

        if (!Enum.IsDefined(Decision))
        {
            errors[nameof(Decision)] = new[] { $"Unknown decision '{Decision}'." };
        }

        if (Decision == HumanDecision.Revise && string.IsNullOrWhiteSpace(Feedback))
        {
            errors[nameof(Feedback)] = new[] { "Feedback is required when requesting a revision." };
        }

        if (Feedback is { Length: > 8_000 })
        {
            errors[nameof(Feedback)] = new[] { "Feedback must be at most 8000 characters." };
        }

        return errors;
    }
}

public sealed record CancelWorkflowRequest
{
    public string? Reason { get; init; }
}

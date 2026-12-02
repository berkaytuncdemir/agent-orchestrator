using AgentOrchestrator.Domain.Common;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.Events;
using AgentOrchestrator.Domain.Exceptions;
using AgentOrchestrator.Domain.StateMachine;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Domain.Entities;

/// <summary>
/// Aggregate root for one execution of a user goal. It owns the agent steps (the DAG the UI
/// renders) and the message log, enforces every lifecycle rule through the workflow and step
/// state machines, and records domain events in the exact order things happened.
/// </summary>
public sealed class WorkflowRun : AggregateRoot
{
    public const int MinGoalLength = 10;
    public const int MaxGoalLength = 4_000;
    public const int MaxPlanTasks = 12;
    public const int MaxModelLength = 100;
    public const int MaxCreatedByLength = 200;

    private readonly List<AgentStep> _steps = new();
    private readonly List<AgentMessage> _messages = new();

    private WorkflowRun()
    {
        Goal = string.Empty;
        Title = string.Empty;
        Model = string.Empty;
        Policy = ExecutionPolicy.Default;
        TotalUsage = TokenUsage.Zero;
    }

    private WorkflowRun(
        Guid id,
        string goal,
        LlmProviderKind provider,
        string model,
        ExecutionPolicy policy,
        DateTime createdAtUtc,
        string? createdBy)
        : base(id)
    {
        CreatedBy = createdBy;
        Goal = goal;
        Title = BuildTitle(goal);
        Provider = provider;
        Model = model;
        Policy = policy;
        Status = WorkflowStatus.Pending;
        TotalUsage = TokenUsage.Zero;
        CreatedAtUtc = createdAtUtc;
    }

    public string Goal { get; private set; }

    /// <summary>A short display title derived from the goal.</summary>
    public string Title { get; private set; }

    public WorkflowStatus Status { get; private set; }

    public LlmProviderKind Provider { get; private set; }

    public string Model { get; private set; }

    public ExecutionPolicy Policy { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// Subject id of the user who started the run; <c>null</c> for runs created without an
    /// authenticated caller. Only the owner or an administrator may steer the run.
    /// </summary>
    public string? CreatedBy { get; private set; }

    public DateTime? StartedAtUtc { get; private set; }

    public DateTime? CompletedAtUtc { get; private set; }

    /// <summary>The final Markdown report produced by the synthesis step.</summary>
    public string? FinalOutput { get; private set; }

    public string? FinalOutputJson { get; private set; }

    public string? FailureReason { get; private set; }

    public Guid? PendingApprovalStepId { get; private set; }

    public TokenUsage TotalUsage { get; private set; }

    public long TotalLatencyMs { get; private set; }

    /// <summary>Highest message sequence number issued so far.</summary>
    public long LastMessageSequence { get; private set; }

    public IReadOnlyList<AgentStep> Steps => _steps.AsReadOnly();

    public IReadOnlyList<AgentMessage> Messages => _messages.AsReadOnly();

    public bool IsTerminal => WorkflowStateMachine.Definition.IsTerminal(Status);

    public IReadOnlyList<WorkflowTrigger> PermittedTriggers =>
        WorkflowStateMachine.Definition.GetPermittedTriggers(Status, this);

    public static WorkflowRun Create(
        Guid id,
        string goal,
        LlmProviderKind provider,
        string model,
        ExecutionPolicy policy,
        DateTime nowUtc,
        string? createdBy = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var normalizedGoal = Guard.NotNullOrWhiteSpace(goal, nameof(goal), MaxGoalLength);
        if (normalizedGoal.Length < MinGoalLength)
        {
            throw new DomainException($"Goal must be at least {MinGoalLength} characters.");
        }

        if (!Enum.IsDefined(provider))
        {
            throw new DomainException($"Unknown LLM provider '{provider}'.");
        }

        var run = new WorkflowRun(
            id,
            normalizedGoal,
            provider,
            Guard.NotNullOrWhiteSpace(model, nameof(model), MaxModelLength),
            policy,
            Guard.Utc(nowUtc, nameof(nowUtc)),
            createdBy is null ? null : Guard.NotNullOrWhiteSpace(createdBy, nameof(createdBy), MaxCreatedByLength));

        run.Raise(new WorkflowCreatedDomainEvent(run.Id, run.Goal, run.Provider, run.Model, nowUtc));
        return run;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// Whether <paramref name="userId"/> may steer this run (approve, revise, abort, cancel).
    /// Runs without an owner can be steered by any authenticated caller.
    /// </summary>
    public bool CanBeSteeredBy(string? userId, bool isAdministrator) =>
        isAdministrator || CreatedBy is null || (userId is not null && string.Equals(CreatedBy, userId, StringComparison.Ordinal));

    public AgentStep GetStep(Guid stepId) =>
        _steps.Find(s => s.Id == stepId)
        ?? throw new DomainException($"Step '{stepId}' does not belong to workflow '{Id}'.");

    public IReadOnlyList<AgentStep> GetDependencies(Guid stepId)
    {
        var step = GetStep(stepId);
        return step.DependsOn.Select(GetStep).ToList();
    }

    /// <summary>Task steps in a stable topological order (dependencies first, then plan order).</summary>
    public IReadOnlyList<AgentStep> GetExecutionOrder()
    {
        var tasks = _steps.Where(s => s.Kind == AgentStepKind.Task).ToList();
        var taskIds = tasks.Select(t => t.Id).ToHashSet();

        // Only task-to-task edges matter for ordering; root tasks also depend on the planning step.
        var inDegree = tasks.ToDictionary(t => t.Id, t => t.DependsOn.Count(taskIds.Contains));
        var dependents = tasks.ToDictionary(t => t.Id, _ => new List<AgentStep>());
        foreach (var task in tasks)
        {
            foreach (var dependency in task.DependsOn.Where(taskIds.Contains))
            {
                dependents[dependency].Add(task);
            }
        }

        var ready = new PriorityQueue<AgentStep, int>();
        foreach (var task in tasks.Where(t => inDegree[t.Id] == 0))
        {
            ready.Enqueue(task, task.Sequence);
        }

        var ordered = new List<AgentStep>(tasks.Count);
        while (ready.TryDequeue(out var next, out _))
        {
            ordered.Add(next);
            foreach (var dependent in dependents[next.Id])
            {
                inDegree[dependent.Id]--;
                if (inDegree[dependent.Id] == 0)
                {
                    ready.Enqueue(dependent, dependent.Sequence);
                }
            }
        }

        if (ordered.Count != tasks.Count)
        {
            throw new DomainException("The task graph contains a cycle.");
        }

        return ordered;
    }

    // ------------------------------------------------------------------ planning

    /// <summary>Moves the run to Planning and starts the orchestrator's planning step.</summary>
    public AgentStep BeginPlanning(DateTime nowUtc)
    {
        Transition(WorkflowTrigger.StartPlanning, nowUtc, "Worker picked up the workflow.");
        StartedAtUtc = nowUtc;

        var step = AddStep(
            AgentStepKind.Planning,
            AgentRole.Orchestrator,
            "Hedef analizi ve görev planı",
            Goal,
            taskKey: null,
            parentStepId: null,
            iteration: 1,
            requiresHumanApproval: false,
            nowUtc);

        MutateStep(step.Id, s => s.Start(nowUtc), nowUtc);
        return step;
    }

    /// <summary>
    /// Validates the plan (unique keys, known dependencies, no cycles, specialist roles only),
    /// completes the planning step and materialises one task step per planned task.
    /// </summary>
    public IReadOnlyList<AgentStep> AcceptPlan(
        Guid planningStepId,
        IReadOnlyList<PlannedTask> tasks,
        string planSummary,
        string planJson,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        EnsureStatus(WorkflowStatus.Planning);

        var planningStep = GetStep(planningStepId);
        if (planningStep.Kind != AgentStepKind.Planning)
        {
            throw new DomainException("Only a planning step can accept a plan.");
        }

        ValidatePlan(tasks);

        MutateStep(planningStepId, s =>
        {
            s.RecordOutput(planSummary, planJson);
            s.Complete(nowUtc);
        }, nowUtc);

        var created = new Dictionary<string, AgentStep>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tasks)
        {
            var requiresApproval = task.RequiresHumanApproval
                || (Policy.RequireApprovalForArchitecture && task.Role == AgentRole.Architect);

            var step = new AgentStep(
                Guid.NewGuid(),
                Id,
                _steps.Count + 1,
                AgentStepKind.Task,
                task.Role,
                task.Title,
                task.Instruction,
                task.Key,
                parentStepId: null,
                iteration: 1,
                requiresApproval,
                Policy.MaxRevisions,
                Policy.MaxHumanRevisions,
                nowUtc);

            var dependencies = task.DependsOn.Count == 0
                ? new[] { planningStepId }
                : task.DependsOn.Select(k => created[k].Id).ToArray();
            step.SetDependencies(dependencies);

            _steps.Add(step);
            created[task.Key] = step;
            RaiseStepCreated(step, nowUtc);
        }

        Transition(WorkflowTrigger.PlanAccepted, nowUtc, $"Plan accepted with {tasks.Count} task(s).");
        return created.Values.OrderBy(s => s.Sequence).ToList();
    }

    // ------------------------------------------------------------------ task execution

    public void StartStep(Guid stepId, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.Running);
        var step = GetStep(stepId);
        if (step.Kind != AgentStepKind.Task)
        {
            throw new DomainException("Only task steps are started explicitly.");
        }

        var unfinished = step.DependsOn.Select(GetStep).Where(d => d.Status != AgentStepStatus.Completed).ToList();
        if (unfinished.Count > 0)
        {
            throw new DomainException(
                $"Step '{step.Title}' cannot start; unfinished dependencies: {string.Join(", ", unfinished.Select(d => d.Title))}.");
        }

        MutateStep(stepId, s => s.Start(nowUtc), nowUtc);
    }

    public void RecordStepOutput(Guid stepId, string content, string? outputJson, DateTime nowUtc) =>
        MutateStep(stepId, s => s.RecordOutput(content, outputJson), nowUtc);

    /// <summary>Accumulates token usage and latency on the step and the run.</summary>
    public void RecordUsage(Guid stepId, string model, TokenUsage usage, long latencyMs, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(usage);
        EnsureNotTerminal();
        var step = GetStep(stepId);
        step.AddUsage(usage, latencyMs);
        TotalUsage += usage;
        TotalLatencyMs += latencyMs;
        Touch();
        Raise(new TokenUsageRecordedDomainEvent(Id, stepId, step.Role, model, usage, latencyMs, TotalUsage, nowUtc));
    }

    public void SubmitForReview(Guid stepId, DateTime nowUtc) =>
        MutateStep(stepId, s => s.SubmitForReview(nowUtc), nowUtc);

    /// <summary>Creates and starts a critic review step for the given task step.</summary>
    public AgentStep BeginReview(Guid taskStepId, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.Running);
        var task = GetStep(taskStepId);
        if (task.Kind != AgentStepKind.Task)
        {
            throw new DomainException("Only task steps can be reviewed.");
        }

        if (task.Status != AgentStepStatus.Reviewing)
        {
            throw new DomainException($"Task '{task.Title}' must be submitted for review first (was {task.Status}).");
        }

        var iteration = _steps.Count(s => s.Kind == AgentStepKind.Review && s.ParentStepId == taskStepId) + 1;
        var review = AddStep(
            AgentStepKind.Review,
            AgentRole.Critic,
            $"İnceleme #{iteration}: {Truncate(task.Title, AgentStep.MaxTitleLength - 20)}",
            $"Review the output of task '{task.Title}' against its instruction and the overall goal.",
            taskKey: null,
            parentStepId: taskStepId,
            iteration,
            requiresHumanApproval: false,
            nowUtc,
            dependsOn: new[] { taskStepId });

        MutateStep(review.Id, s => s.BeginReview(nowUtc), nowUtc);
        return review;
    }

    public void CompleteReview(Guid reviewStepId, string summary, string reviewJson, DateTime nowUtc)
    {
        var review = GetStep(reviewStepId);
        if (review.Kind != AgentStepKind.Review)
        {
            throw new DomainException("Step is not a review step.");
        }

        MutateStep(reviewStepId, s =>
        {
            s.RecordOutput(summary, reviewJson);
            s.Complete(nowUtc);
        }, nowUtc);
    }

    /// <summary>Sends a task back to its agent. Throws <see cref="RevisionLimitExceededException"/> when the breaker is open.</summary>
    public void RequestRevision(Guid taskStepId, string feedback, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.Running);
        MutateStep(taskStepId, s => s.RequestRevision(feedback, nowUtc), nowUtc);
    }

    /// <summary>Opens the circuit breaker on a task whose revision budget is exhausted.</summary>
    public CircuitBreakerAction TripCircuitBreaker(Guid taskStepId, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.Running);
        var step = GetStep(taskStepId);
        step.TripCircuitBreaker();
        Touch();
        Raise(new CircuitBreakerTrippedDomainEvent(
            Id, step.Id, step.Role, step.RevisionCount, step.MaxRevisions, Policy.CircuitBreakerAction, nowUtc));
        return Policy.CircuitBreakerAction;
    }

    public void CompleteStep(Guid stepId, DateTime nowUtc) =>
        MutateStep(stepId, s => s.Complete(nowUtc), nowUtc);

    public void FailStep(Guid stepId, string error, DateTime nowUtc) =>
        MutateStep(stepId, s => s.Fail(error, nowUtc), nowUtc);

    // ------------------------------------------------------------------ human in the loop

    /// <summary>Pauses the workflow until a human decides on the given task step.</summary>
    public void RequestHumanApproval(Guid stepId, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.Running);
        var step = GetStep(stepId);
        if (step.Kind != AgentStepKind.Task)
        {
            throw new DomainException("Only task steps can request human approval.");
        }

        MutateStep(stepId, s => s.RequireHumanApproval(nowUtc), nowUtc);
        PendingApprovalStepId = stepId;
        Transition(WorkflowTrigger.RequestApproval, nowUtc, $"Waiting for human approval of '{step.Title}'.");
        Raise(new HumanApprovalRequestedDomainEvent(
            Id, step.Id, step.Role, step.Title, step.Output, step.CircuitBreakerTripped, nowUtc));
    }

    /// <summary>Applies a human decision. <see cref="HumanDecision.Abort"/> cancels the whole run.</summary>
    public void ResolveHumanApproval(Guid stepId, HumanDecision decision, string? feedback, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.AwaitingApproval);
        if (PendingApprovalStepId != stepId)
        {
            throw new DomainException($"Step '{stepId}' is not waiting for approval.");
        }

        var trimmedFeedback = string.IsNullOrWhiteSpace(feedback) ? null : feedback.Trim();
        switch (decision)
        {
            case HumanDecision.Approve:
                MutateStep(stepId, s => s.HumanApprove(nowUtc), nowUtc);
                break;
            case HumanDecision.Revise:
                if (trimmedFeedback is null)
                {
                    throw new DomainException("A revision request needs written feedback.");
                }

                MutateStep(stepId, s => s.HumanRevise(trimmedFeedback, nowUtc), nowUtc);
                break;
            case HumanDecision.Abort:
                break;
            default:
                throw new DomainException($"Unknown human decision '{decision}'.");
        }

        PendingApprovalStepId = null;
        Raise(new HumanApprovalResolvedDomainEvent(Id, stepId, decision, trimmedFeedback, nowUtc));

        if (decision == HumanDecision.Abort)
        {
            Cancel(trimmedFeedback is null ? "Aborted by a human reviewer." : $"Aborted by a human reviewer: {trimmedFeedback}", nowUtc);
            return;
        }

        Transition(WorkflowTrigger.ApprovalResolved, nowUtc, $"Human decision: {decision}.");
    }

    // ------------------------------------------------------------------ synthesis & completion

    public AgentStep BeginSynthesis(DateTime nowUtc)
    {
        Transition(WorkflowTrigger.BeginSynthesis, nowUtc, "All tasks completed.");
        var taskIds = _steps.Where(s => s.Kind == AgentStepKind.Task).Select(s => s.Id).ToArray();
        var step = AddStep(
            AgentStepKind.Synthesis,
            AgentRole.Orchestrator,
            "Nihai rapor sentezi",
            "Merge every approved task output into a single coherent final report.",
            taskKey: null,
            parentStepId: null,
            iteration: 1,
            requiresHumanApproval: false,
            nowUtc,
            dependsOn: taskIds);

        MutateStep(step.Id, s => s.Start(nowUtc), nowUtc);
        return step;
    }

    public void Complete(Guid synthesisStepId, string finalMarkdown, string finalJson, DateTime nowUtc)
    {
        EnsureStatus(WorkflowStatus.Synthesizing);
        var step = GetStep(synthesisStepId);
        if (step.Kind != AgentStepKind.Synthesis)
        {
            throw new DomainException("Only the synthesis step can complete a workflow.");
        }

        MutateStep(synthesisStepId, s =>
        {
            s.RecordOutput(finalMarkdown, finalJson);
            s.Complete(nowUtc);
        }, nowUtc);

        FinalOutput = step.Output;
        FinalOutputJson = step.OutputJson;
        CompletedAtUtc = nowUtc;
        Transition(WorkflowTrigger.Complete, nowUtc, "Final report produced.");
    }

    /// <summary>Fails the run and closes every open step. Returns false when already terminal.</summary>
    public bool Fail(string reason, DateTime nowUtc)
    {
        if (IsTerminal)
        {
            return false;
        }

        FailureReason = Guard.NotNullOrWhiteSpace(reason, nameof(reason), 4_000);
        CloseOpenSteps(nowUtc, failActive: true, FailureReason);
        PendingApprovalStepId = null;
        CompletedAtUtc = nowUtc;
        Transition(WorkflowTrigger.Fail, nowUtc, FailureReason);
        return true;
    }

    /// <summary>Cancels the run and skips every open step. Returns false when already terminal.</summary>
    public bool Cancel(string reason, DateTime nowUtc)
    {
        if (IsTerminal)
        {
            return false;
        }

        var normalized = Guard.NotNullOrWhiteSpace(reason, nameof(reason), 4_000);
        FailureReason = normalized;
        CloseOpenSteps(nowUtc, failActive: false, normalized);
        PendingApprovalStepId = null;
        CompletedAtUtc = nowUtc;
        Transition(WorkflowTrigger.Cancel, nowUtc, normalized);
        return true;
    }

    // ------------------------------------------------------------------ messages

    public AgentMessage RecordMessage(
        Guid? stepId,
        AgentRole from,
        AgentRole? to,
        MessageType type,
        string content,
        DateTime nowUtc,
        string? payloadJson = null,
        TokenUsage? usage = null,
        long? latencyMs = null)
    {
        if (stepId.HasValue)
        {
            _ = GetStep(stepId.Value);
        }

        var message = new AgentMessage(
            Guid.NewGuid(),
            Id,
            LastMessageSequence + 1,
            stepId,
            from,
            to,
            type,
            Truncate(content, AgentMessage.MaxContentLength),
            payloadJson,
            usage ?? TokenUsage.Zero,
            latencyMs,
            nowUtc);

        LastMessageSequence = message.Sequence;
        _messages.Add(message);
        Touch();
        Raise(new AgentMessageRecordedDomainEvent(
            Id, message.Id, message.Sequence, stepId, from, to, type, message.Content, message.PayloadJson, message.Usage, latencyMs, nowUtc));
        return message;
    }

    // ------------------------------------------------------------------ internals

    private AgentStep AddStep(
        AgentStepKind kind,
        AgentRole role,
        string title,
        string instruction,
        string? taskKey,
        Guid? parentStepId,
        int iteration,
        bool requiresHumanApproval,
        DateTime nowUtc,
        IReadOnlyList<Guid>? dependsOn = null)
    {
        EnsureNotTerminal();
        var step = new AgentStep(
            Guid.NewGuid(),
            Id,
            _steps.Count + 1,
            kind,
            role,
            title,
            Truncate(instruction, AgentStep.MaxInstructionLength),
            taskKey,
            parentStepId,
            iteration,
            requiresHumanApproval,
            Policy.MaxRevisions,
            Policy.MaxHumanRevisions,
            nowUtc);

        if (dependsOn is { Count: > 0 })
        {
            step.SetDependencies(dependsOn);
        }

        _steps.Add(step);
        Touch();
        RaiseStepCreated(step, nowUtc);
        return step;
    }

    private void RaiseStepCreated(AgentStep step, DateTime nowUtc) =>
        Raise(new AgentStepCreatedDomainEvent(
            Id,
            step.Id,
            step.Sequence,
            step.Kind,
            step.Role,
            step.Title,
            step.TaskKey,
            step.ParentStepId,
            step.Iteration,
            step.DependsOn.ToArray(),
            step.RequiresHumanApproval,
            nowUtc));

    private void MutateStep(Guid stepId, Action<AgentStep> mutation, DateTime nowUtc)
    {
        EnsureNotTerminal();
        Guard.Utc(nowUtc, nameof(nowUtc));
        var step = GetStep(stepId);
        var before = step.Status;
        mutation(step);
        Touch();
        if (step.Status != before)
        {
            Raise(new AgentStepStatusChangedDomainEvent(Id, step.Id, step.Role, before, step.Status, step.RevisionCount, nowUtc));
        }
    }

    private void CloseOpenSteps(DateTime nowUtc, bool failActive, string reason)
    {
        foreach (var step in _steps.Where(s => !s.IsTerminal).ToList())
        {
            var before = step.Status;
            if (failActive && step.Status != AgentStepStatus.Idle)
            {
                step.Fail(reason, nowUtc);
            }
            else
            {
                step.Skip(nowUtc);
            }

            Raise(new AgentStepStatusChangedDomainEvent(Id, step.Id, step.Role, before, step.Status, step.RevisionCount, nowUtc));
        }
    }

    private void Transition(WorkflowTrigger trigger, DateTime nowUtc, string? reason)
    {
        Guard.Utc(nowUtc, nameof(nowUtc));
        var from = Status;
        Status = WorkflowStateMachine.Definition.Fire(Status, trigger, this);
        Touch();
        Raise(new WorkflowStatusChangedDomainEvent(Id, from, Status, reason, nowUtc));
    }

    private void EnsureStatus(WorkflowStatus expected)
    {
        if (Status != expected)
        {
            throw new DomainException($"Workflow '{Id}' must be {expected} for this operation (was {Status}).");
        }
    }

    private void EnsureNotTerminal()
    {
        if (IsTerminal)
        {
            throw new DomainException($"Workflow '{Id}' is already {Status}.");
        }
    }

    private static void ValidatePlan(IReadOnlyList<PlannedTask> tasks)
    {
        if (tasks.Count == 0)
        {
            throw new DomainException("A plan needs at least one task.");
        }

        if (tasks.Count > MaxPlanTasks)
        {
            throw new DomainException($"A plan can contain at most {MaxPlanTasks} tasks (was {tasks.Count}).");
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tasks)
        {
            Guard.NotNullOrWhiteSpace(task.Key, "Task key", 40);
            if (!keys.Add(task.Key))
            {
                throw new DomainException($"Duplicate task key '{task.Key}'.");
            }

            if (task.Role is not (AgentRole.Researcher or AgentRole.Architect))
            {
                throw new DomainException($"Task '{task.Key}' has role {task.Role}; only Researcher and Architect can own tasks.");
            }
        }

        // Dependencies must reference tasks declared earlier: this rules out unknown keys,
        // self-references and cycles in a single pass and keeps plan order executable.
        var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tasks)
        {
            foreach (var dependency in task.DependsOn)
            {
                if (!keys.Contains(dependency))
                {
                    throw new DomainException($"Task '{task.Key}' depends on unknown task '{dependency}'.");
                }

                if (!declared.Contains(dependency))
                {
                    throw new DomainException(
                        $"Task '{task.Key}' depends on '{dependency}', which is not declared before it (cycle or forward reference).");
                }
            }

            declared.Add(task.Key);
        }
    }

    private static string BuildTitle(string goal)
    {
        var singleLine = goal.ReplaceLineEndings(" ");
        return Truncate(singleLine, 80);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength - 1), "…");
}

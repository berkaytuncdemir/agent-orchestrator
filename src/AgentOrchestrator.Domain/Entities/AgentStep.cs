using AgentOrchestrator.Domain.Common;
using AgentOrchestrator.Domain.Enums;
using AgentOrchestrator.Domain.Exceptions;
using AgentOrchestrator.Domain.StateMachine;
using AgentOrchestrator.Domain.ValueObjects;

namespace AgentOrchestrator.Domain.Entities;

/// <summary>
/// A unit of work performed by one agent: planning, a task, a critic review or the final
/// synthesis. Steps form a DAG (via <see cref="DependsOn"/> and <see cref="ParentStepId"/>) that
/// the UI renders as nodes. All mutations go through <see cref="WorkflowRun"/>, which owns the
/// aggregate's invariants and raises the domain events.
/// </summary>
public sealed class AgentStep : Entity
{
    public const int MaxTitleLength = 200;
    public const int MaxInstructionLength = 8_000;
    public const int MaxOutputLength = 200_000;

    private readonly List<Guid> _dependsOn = new();

    private AgentStep()
    {
        Title = string.Empty;
        Instruction = string.Empty;
        Usage = TokenUsage.Zero;
    }

    internal AgentStep(
        Guid id,
        Guid workflowRunId,
        int sequence,
        AgentStepKind kind,
        AgentRole role,
        string title,
        string instruction,
        string? taskKey,
        Guid? parentStepId,
        int iteration,
        bool requiresHumanApproval,
        int maxRevisions,
        int maxHumanRevisions,
        DateTime createdAtUtc)
        : base(id)
    {
        WorkflowRunId = workflowRunId;
        Sequence = sequence;
        Kind = kind;
        Role = role;
        Title = Guard.NotNullOrWhiteSpace(title, nameof(title), MaxTitleLength);
        Instruction = Guard.NotNullOrWhiteSpace(instruction, nameof(instruction), MaxInstructionLength);
        TaskKey = string.IsNullOrWhiteSpace(taskKey) ? null : taskKey.Trim();
        ParentStepId = parentStepId;
        Iteration = Guard.InRange(iteration, 1, 1_000, nameof(iteration));
        RequiresHumanApproval = requiresHumanApproval;
        MaxRevisions = maxRevisions;
        MaxHumanRevisions = maxHumanRevisions;
        Status = AgentStepStatus.Idle;
        Usage = TokenUsage.Zero;
        CreatedAtUtc = Guard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid WorkflowRunId { get; private set; }

    /// <summary>Creation order inside the workflow (1-based).</summary>
    public int Sequence { get; private set; }

    public AgentStepKind Kind { get; private set; }

    public AgentRole Role { get; private set; }

    public string Title { get; private set; }

    public string Instruction { get; private set; }

    /// <summary>The plan's identifier for task steps (e.g. "t1"); null for other kinds.</summary>
    public string? TaskKey { get; private set; }

    /// <summary>For review steps: the task step that is being reviewed.</summary>
    public Guid? ParentStepId { get; private set; }

    /// <summary>For review steps: 1 for the first review of a task, 2 for the second, ...</summary>
    public int Iteration { get; private set; }

    public IReadOnlyList<Guid> DependsOn => _dependsOn.AsReadOnly();

    public bool RequiresHumanApproval { get; private set; }

    public AgentStepStatus Status { get; private set; }

    public int RevisionCount { get; private set; }

    public int MaxRevisions { get; private set; }

    public int HumanRevisionCount { get; private set; }

    public int MaxHumanRevisions { get; private set; }

    public bool CircuitBreakerTripped { get; private set; }

    /// <summary>Number of times the agent produced output for this step.</summary>
    public int AttemptCount { get; private set; }

    public string? Output { get; private set; }

    public string? OutputJson { get; private set; }

    /// <summary>The most recent critic or human feedback that triggered a revision.</summary>
    public string? LastFeedback { get; private set; }

    public string? ErrorMessage { get; private set; }

    public TokenUsage Usage { get; private set; }

    public long TotalLatencyMs { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime? StartedAtUtc { get; private set; }

    public DateTime? CompletedAtUtc { get; private set; }

    public bool IsTerminal => AgentStepStateMachine.Definition.IsTerminal(Status);

    public bool CanRequestRevision => RevisionCount < MaxRevisions;

    public bool CanRequestHumanRevision => HumanRevisionCount < MaxHumanRevisions;

    public IReadOnlyList<AgentStepTrigger> PermittedTriggers =>
        AgentStepStateMachine.Definition.GetPermittedTriggers(Status, this);

    internal void SetDependencies(IEnumerable<Guid> stepIds)
    {
        if (Status != AgentStepStatus.Idle)
        {
            throw new DomainException("Dependencies can only be set before a step starts.");
        }

        _dependsOn.Clear();
        _dependsOn.AddRange(stepIds.Distinct());
    }

    internal void Start(DateTime nowUtc)
    {
        Fire(AgentStepTrigger.Start, nowUtc);
        StartedAtUtc ??= nowUtc;
    }

    internal void BeginReview(DateTime nowUtc)
    {
        Fire(AgentStepTrigger.BeginReview, nowUtc);
        StartedAtUtc ??= nowUtc;
    }

    internal void RecordOutput(string content, string? outputJson)
    {
        if (Status is not (AgentStepStatus.Thinking or AgentStepStatus.Reviewing))
        {
            throw new DomainException($"Output can only be recorded while a step is Thinking or Reviewing (was {Status}).");
        }

        Output = Guard.NotNullOrWhiteSpace(content, nameof(content), MaxOutputLength);
        OutputJson = string.IsNullOrWhiteSpace(outputJson) ? null : outputJson;
        AttemptCount++;
    }

    internal void AddUsage(TokenUsage usage, long latencyMs)
    {
        ArgumentNullException.ThrowIfNull(usage);
        Usage += usage;
        TotalLatencyMs += Guard.NotNegative(latencyMs, nameof(latencyMs));
    }

    internal void SubmitForReview(DateTime nowUtc)
    {
        if (Output is null)
        {
            throw new DomainException("A step cannot be submitted for review before it has produced output.");
        }

        Fire(AgentStepTrigger.SubmitForReview, nowUtc);
    }

    internal void RequestRevision(string feedback, DateTime nowUtc)
    {
        if (!CanRequestRevision)
        {
            throw new RevisionLimitExceededException(Id, MaxRevisions);
        }

        LastFeedback = Guard.NotNullOrWhiteSpace(feedback, nameof(feedback), MaxOutputLength);
        Fire(AgentStepTrigger.RequestRevision, nowUtc);
        RevisionCount++;
    }

    internal void TripCircuitBreaker()
    {
        if (Status != AgentStepStatus.Reviewing)
        {
            throw new DomainException("The circuit breaker can only trip while a step is being reviewed.");
        }

        if (CanRequestRevision)
        {
            throw new DomainException("The circuit breaker cannot trip while revision budget remains.");
        }

        CircuitBreakerTripped = true;
    }

    internal void RequireHumanApproval(DateTime nowUtc) => Fire(AgentStepTrigger.RequireHumanApproval, nowUtc);

    internal void Complete(DateTime nowUtc)
    {
        if (Output is null)
        {
            throw new DomainException("A step cannot complete without output.");
        }

        Fire(AgentStepTrigger.Complete, nowUtc);
    }

    internal void HumanApprove(DateTime nowUtc) => Fire(AgentStepTrigger.HumanApprove, nowUtc);

    internal void HumanRevise(string feedback, DateTime nowUtc)
    {
        if (!CanRequestHumanRevision)
        {
            throw new DomainException(
                $"Step '{Id}' reached the maximum of {MaxHumanRevisions} human revision(s).");
        }

        LastFeedback = Guard.NotNullOrWhiteSpace(feedback, nameof(feedback), MaxOutputLength);
        Fire(AgentStepTrigger.HumanRevise, nowUtc);
        HumanRevisionCount++;
    }

    internal void Fail(string error, DateTime nowUtc)
    {
        ErrorMessage = Guard.NotNullOrWhiteSpace(error, nameof(error), 4_000);
        Fire(AgentStepTrigger.Fail, nowUtc);
    }

    internal void Skip(DateTime nowUtc) => Fire(AgentStepTrigger.Skip, nowUtc);

    private void Fire(AgentStepTrigger trigger, DateTime nowUtc)
    {
        Status = AgentStepStateMachine.Definition.Fire(Status, trigger, this);
        if (IsTerminal)
        {
            CompletedAtUtc = Guard.Utc(nowUtc, nameof(nowUtc));
        }
    }
}

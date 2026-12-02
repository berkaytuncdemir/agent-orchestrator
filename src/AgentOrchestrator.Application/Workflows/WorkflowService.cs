using AgentOrchestrator.Application.Abstractions.Llm;
using AgentOrchestrator.Application.Abstractions.Messaging;
using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Application.Abstractions.Security;
using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.Orchestration;
using AgentOrchestrator.Application.Realtime;
using AgentOrchestrator.Application.Workflows.Dtos;
using AgentOrchestrator.Application.Workflows.Requests;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application.Workflows;

public sealed class WorkflowService : IWorkflowService
{
    public const int MaxPageSize = 100;
    public const int MaxMessageBatch = 1_000;

    private readonly IWorkflowRunRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDomainEventDispatcher _dispatcher;
    private readonly IWorkflowQueue _queue;
    private readonly ILlmProviderResolver _providers;
    private readonly IHumanApprovalGate _approvalGate;
    private readonly IWorkflowExecutionRegistry _executions;
    private readonly ICurrentUser _currentUser;
    private readonly OrchestratorOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<WorkflowService> _logger;

    public WorkflowService(
        IWorkflowRunRepository repository,
        IUnitOfWork unitOfWork,
        IDomainEventDispatcher dispatcher,
        IWorkflowQueue queue,
        ILlmProviderResolver providers,
        IHumanApprovalGate approvalGate,
        IWorkflowExecutionRegistry executions,
        ICurrentUser currentUser,
        IOptions<OrchestratorOptions> options,
        TimeProvider time,
        ILogger<WorkflowService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _repository = repository;
        _unitOfWork = unitOfWork;
        _dispatcher = dispatcher;
        _queue = queue;
        _providers = providers;
        _approvalGate = approvalGate;
        _executions = executions;
        _currentUser = currentUser;
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task<WorkflowDetailDto> CreateAsync(CreateWorkflowRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ThrowIfInvalid(request.Validate());

        var requested = request.Provider ?? _options.DefaultProvider;
        var effective = _providers.ResolveEffectiveKind(requested);

        // A model name only makes sense for the provider it was chosen for.
        var model = effective == requested && !string.IsNullOrWhiteSpace(request.Model)
            ? request.Model.Trim()
            : _options.DefaultModelFor(effective);

        var run = WorkflowRun.Create(
            Guid.NewGuid(),
            request.Goal,
            effective,
            model,
            _options.ToPolicy(request.MaxRevisions, request.RequireApprovalForArchitecture),
            Now,
            _currentUser.UserId);

        if (effective != requested)
        {
            run.RecordMessage(null, AgentRole.System, null, MessageType.Warning,
                $"{requested} için API anahtarı yapılandırılmamış; iş akışı simülasyon modunda ({effective}) çalışacak.", Now);
        }

        await _repository.AddAsync(run, cancellationToken).ConfigureAwait(false);
        await _unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await _dispatcher.DispatchAsync(run, cancellationToken).ConfigureAwait(false);
        await _queue.EnqueueAsync(run.Id, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Workflow {WorkflowRunId} queued on {Provider}/{Model}", run.Id, run.Provider, run.Model);
        return run.ToDetailDto();
    }

    public async Task<WorkflowDetailDto> GetAsync(Guid workflowRunId, CancellationToken cancellationToken)
    {
        var run = await LoadAsync(workflowRunId, cancellationToken).ConfigureAwait(false);
        return run.ToDetailDto();
    }

    public async Task<PagedResult<WorkflowSummaryDto>> ListAsync(int page, int pageSize, WorkflowStatus? status, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (page < 1)
        {
            errors[nameof(page)] = new[] { "page must be 1 or greater." };
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors[nameof(pageSize)] = new[] { $"pageSize must be between 1 and {MaxPageSize}." };
        }

        ThrowIfInvalid(errors);

        var (items, total) = await _repository.ListAsync(page, pageSize, status, cancellationToken).ConfigureAwait(false);
        return new PagedResult<WorkflowSummaryDto>(items.Select(r => r.ToSummaryDto()).ToList(), page, pageSize, total);
    }

    public async Task<IReadOnlyList<AgentMessageDto>> GetMessagesAsync(Guid workflowRunId, long afterSequence, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaxMessageBatch || afterSequence < 0)
        {
            ThrowIfInvalid(new Dictionary<string, string[]>
            {
                ["limit"] = new[] { $"limit must be between 1 and {MaxMessageBatch}; afterSequence must not be negative." },
            });
        }

        var messages = await _repository.GetMessagesAsync(workflowRunId, afterSequence, limit, cancellationToken).ConfigureAwait(false);
        if (messages.Count == 0)
        {
            // Distinguish "no new messages" from "unknown workflow".
            _ = await LoadAsync(workflowRunId, cancellationToken).ConfigureAwait(false);
        }

        return messages.Select(m => m.ToDto()).ToList();
    }

    public async Task<WorkflowMetricsDto> GetMetricsAsync(Guid workflowRunId, CancellationToken cancellationToken)
    {
        var run = await LoadAsync(workflowRunId, cancellationToken).ConfigureAwait(false);
        return run.ToMetricsDto();
    }

    public async Task SubmitApprovalAsync(Guid workflowRunId, SubmitApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ThrowIfInvalid(request.Validate());

        var run = await LoadAsync(workflowRunId, cancellationToken).ConfigureAwait(false);
        EnsureCanSteer(run);
        if (run.Status != WorkflowStatus.AwaitingApproval || run.PendingApprovalStepId != request.StepId)
        {
            throw new ConflictException($"Workflow '{workflowRunId}' is not waiting for approval of step '{request.StepId}'.");
        }

        // The engine owns the aggregate while it runs; the decision is handed to it, never applied here.
        var delivered = _approvalGate.TrySubmit(
            workflowRunId,
            request.StepId,
            new HumanApprovalDecision(request.Decision, request.Feedback?.Trim()));

        if (!delivered)
        {
            throw new ConflictException(
                $"No active checkpoint is listening for step '{request.StepId}'. The decision may already have been submitted.");
        }

        _logger.LogInformation("Human decision {Decision} delivered for step {StepId} of workflow {WorkflowRunId}",
            request.Decision, request.StepId, workflowRunId);
    }

    public async Task CancelAsync(Guid workflowRunId, CancelWorkflowRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? "Kullanıcı tarafından iptal edildi." : request.Reason.Trim();

        // Ownership is checked against the stored run before anything is signalled.
        var run = await LoadAsync(workflowRunId, cancellationToken).ConfigureAwait(false);
        EnsureCanSteer(run);

        if (_executions.TryCancel(workflowRunId, reason))
        {
            // The engine observes the token, cancels the run and publishes the change.
            return;
        }

        if (!run.Cancel(reason, Now))
        {
            throw new ConflictException($"Workflow '{workflowRunId}' is already {run.Status}.");
        }

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException) when (_executions.TryCancel(workflowRunId, reason))
        {
            // The worker picked the run up between our read and our write and saved first. The
            // engine is registered now, so the cancellation is delivered through its token
            // instead of overwriting the newer state (no lost update).
            _logger.LogInformation("Workflow {WorkflowRunId} started concurrently; cancellation handed to the engine", workflowRunId);
            return;
        }

        await _dispatcher.DispatchAsync(run, cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyList<LlmProviderStatusDto> GetProviders() =>
        Enum.GetValues<LlmProviderKind>()
            .Select(kind => new LlmProviderStatusDto(kind, _providers.IsConfigured(kind), _options.DefaultModelFor(kind)))
            .ToList();

    public async Task<int> RecoverInterruptedAsync(CancellationToken cancellationToken)
    {
        var ids = await _repository.ListNonTerminalIdsAsync(cancellationToken).ConfigureAwait(false);
        var recovered = 0;
        foreach (var id in ids)
        {
            if (_executions.IsRunning(id))
            {
                continue;
            }

            var run = await _repository.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (run is null || run.IsTerminal)
            {
                continue;
            }

            if (run.Status == WorkflowStatus.Pending)
            {
                await _queue.EnqueueAsync(run.Id, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                run.RecordMessage(null, AgentRole.System, null, MessageType.Error,
                    "Sunucu yeniden başlatıldı; yürütme yarıda kaldı.", Now);
                run.Fail("Sunucu yeniden başlatıldığı için yürütme yarıda kaldı.", Now);
                await _unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await _dispatcher.DispatchAsync(run, cancellationToken).ConfigureAwait(false);
            }

            recovered++;
        }

        if (recovered > 0)
        {
            _logger.LogInformation("Recovered {Count} interrupted workflow(s)", recovered);
        }

        return recovered;
    }

    private async Task<WorkflowRun> LoadAsync(Guid workflowRunId, CancellationToken cancellationToken) =>
        await _repository.GetAsync(workflowRunId, cancellationToken).ConfigureAwait(false)
        ?? throw new NotFoundException("Workflow", workflowRunId);

    private void EnsureCanSteer(WorkflowRun run)
    {
        if (!run.CanBeSteeredBy(_currentUser.UserId, _currentUser.IsAdministrator))
        {
            throw new ForbiddenException($"Only the owner of workflow '{run.Id}' or an administrator can steer it.");
        }
    }

    private static void ThrowIfInvalid(IReadOnlyDictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }
    }
}

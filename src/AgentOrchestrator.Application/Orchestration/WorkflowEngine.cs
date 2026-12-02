using System.Globalization;
using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Application.Agents;
using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Application.Configuration;
using AgentOrchestrator.Application.Realtime;
using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgentOrchestrator.Application.Orchestration;

/// <summary>
/// The orchestration engine. Drives a <see cref="WorkflowRun"/> through planning, dependency-ordered
/// task execution with critic review loops (bounded by the circuit breaker), human approval
/// checkpoints and final synthesis. Every state change is persisted and then published before the
/// next (slow) model call, so the dashboard always shows what is happening right now.
/// </summary>
public sealed class WorkflowEngine : IWorkflowEngine
{
    private readonly IWorkflowRunRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDomainEventDispatcher _dispatcher;
    private readonly IOrchestratorAgent _orchestrator;
    private readonly ISpecialistAgentRegistry _specialists;
    private readonly ICriticAgent _critic;
    private readonly IHumanApprovalGate _approvalGate;
    private readonly IWorkflowExecutionRegistry _executions;
    private readonly OrchestratorOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<WorkflowEngine> _logger;

    public WorkflowEngine(
        IWorkflowRunRepository repository,
        IUnitOfWork unitOfWork,
        IDomainEventDispatcher dispatcher,
        IOrchestratorAgent orchestrator,
        ISpecialistAgentRegistry specialists,
        ICriticAgent critic,
        IHumanApprovalGate approvalGate,
        IWorkflowExecutionRegistry executions,
        IOptions<OrchestratorOptions> options,
        TimeProvider time,
        ILogger<WorkflowEngine> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _repository = repository;
        _unitOfWork = unitOfWork;
        _dispatcher = dispatcher;
        _orchestrator = orchestrator;
        _specialists = specialists;
        _critic = critic;
        _approvalGate = approvalGate;
        _executions = executions;
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task ExecuteAsync(Guid workflowRunId, CancellationToken cancellationToken)
    {
        var run = await _repository.GetAsync(workflowRunId, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            _logger.LogWarning("Workflow {WorkflowRunId} was dequeued but does not exist", workflowRunId);
            return;
        }

        if (run.Status != WorkflowStatus.Pending)
        {
            _logger.LogInformation("Skipping workflow {WorkflowRunId} in status {Status}", workflowRunId, run.Status);
            return;
        }

        using var lease = _executions.Register(workflowRunId, cancellationToken);
        using var scope = _logger.BeginScope(new Dictionary<string, object> { ["WorkflowRunId"] = workflowRunId });
        var runtime = new AgentRuntime(run.Provider, run.Model);
        var token = lease.Token;
        var commitFinalState = true;

        try
        {
            await PlanAsync(run, runtime, token).ConfigureAwait(false);

            foreach (var task in run.GetExecutionOrder())
            {
                await ExecuteTaskAsync(run, task.Id, runtime, token).ConfigureAwait(false);
            }

            await SynthesizeAsync(run, runtime, token).ConfigureAwait(false);
            _logger.LogInformation(
                "Workflow {WorkflowRunId} completed: {Tokens} tokens, ${Cost}",
                run.Id,
                run.TotalUsage.TotalTokens,
                run.TotalUsage.EstimatedCostUsd);
        }
        catch (WorkflowAbortedException ex)
        {
            _logger.LogInformation("Workflow {WorkflowRunId} aborted by a human: {Reason}", run.Id, ex.Message);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            var reason = lease.CancellationReason
                ?? (cancellationToken.IsCancellationRequested ? "Sunucu kapanıyor; yürütme durduruldu." : "İptal edildi.");
            if (run.Cancel(reason, Now))
            {
                _logger.LogInformation("Workflow {WorkflowRunId} cancelled: {Reason}", run.Id, reason);
            }
        }
        catch (ConcurrencyConflictException ex)
        {
            // Another writer (for example a cancellation of a run that had not started yet) saved
            // first. The stored state is newer than this in-memory aggregate, so it wins: writing
            // again would only repeat the conflict or overwrite a legitimate change.
            commitFinalState = false;
            _logger.LogWarning(ex, "Workflow {WorkflowRunId} was modified concurrently; keeping the stored state", run.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Workflow {WorkflowRunId} failed", run.Id);
            if (!run.IsTerminal)
            {
                run.RecordMessage(null, AgentRole.System, null, MessageType.Error, DescribeFailure(ex), Now);
                run.Fail(DescribeFailure(ex), Now);
            }
        }
        finally
        {
            if (commitFinalState)
            {
                await CommitAsync(run, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // ------------------------------------------------------------------ planning

    private async Task PlanAsync(WorkflowRun run, AgentRuntime runtime, CancellationToken token)
    {
        var step = run.BeginPlanning(Now);
        run.RecordMessage(step.Id, AgentRole.System, AgentRole.Orchestrator, MessageType.System,
            $"Hedef alındı. Sağlayıcı: {runtime.Provider} · Model: {runtime.Model}. Orchestrator planı hazırlıyor.", Now);
        await CommitAsync(run, token).ConfigureAwait(false);

        var result = await _orchestrator.PlanAsync(new PlanningContext(run.Id, step.Id, run.Goal, runtime), token).ConfigureAwait(false);
        var plan = result.Output;

        RecordThoughts(run, step.Id, AgentRole.Orchestrator, plan.Reasoning);
        run.RecordUsage(step.Id, result.Model, result.Usage, result.LatencyMs, Now);

        var tasks = plan.Tasks
            .Select(t => new Domain.ValueObjects.PlannedTask(
                t.Id,
                t.Role == PlanTaskRole.Architect ? AgentRole.Architect : AgentRole.Researcher,
                t.Title,
                t.Instruction,
                t.DependsOn,
                t.RequiresHumanApproval))
            .ToList();

        var planMarkdown = RenderPlan(plan);
        var created = run.AcceptPlan(step.Id, tasks, planMarkdown, result.OutputJson, Now);
        run.RecordMessage(step.Id, AgentRole.Orchestrator, null, MessageType.Output, planMarkdown, Now,
            result.OutputJson, result.Usage, result.LatencyMs);

        foreach (var task in created)
        {
            run.RecordMessage(task.Id, AgentRole.Orchestrator, task.Role, MessageType.Handoff,
                $"Görev devredildi → {task.Role}: {task.Title}", Now);
        }

        await CommitAsync(run, token).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ tasks

    private async Task ExecuteTaskAsync(WorkflowRun run, Guid stepId, AgentRuntime runtime, CancellationToken token)
    {
        run.StartStep(stepId, Now);
        await CommitAsync(run, token).ConfigureAwait(false);

        var step = run.GetStep(stepId);
        var specialist = _specialists.Get(step.Role);
        var feedbackSource = FeedbackSource.None;
        var iteration = 1;

        while (true)
        {
            token.ThrowIfCancellationRequested();

            // 1) Specialist produces (or revises) the deliverable.
            var dependencies = run.GetDependencies(stepId)
                .Where(d => d.Kind == AgentStepKind.Task && d.Output is not null)
                .Select(d => new DependencyOutput(d.Role, d.Title, d.Output!))
                .ToList();

            var work = await specialist.ExecuteAsync(
                new SpecialistTaskContext(
                    run.Id, stepId, step.Role, run.Goal, step.Title, step.Instruction, dependencies,
                    feedbackSource == FeedbackSource.None ? null : step.Output,
                    feedbackSource == FeedbackSource.None ? null : step.LastFeedback,
                    feedbackSource,
                    iteration,
                    runtime),
                token).ConfigureAwait(false);

            RecordThoughts(run, stepId, step.Role, work.Output.Thoughts);
            run.RecordUsage(stepId, work.Model, work.Usage, work.LatencyMs, Now);
            var markdown = work.Output.ToMarkdown();
            run.RecordStepOutput(stepId, markdown, work.OutputJson, Now);
            run.RecordMessage(stepId, step.Role, AgentRole.Critic, MessageType.Output, markdown, Now,
                work.OutputJson, work.Usage, work.LatencyMs);
            run.SubmitForReview(stepId, Now);

            // 2) Critic reviews it in its own step (a separate node on the canvas).
            var review = run.BeginReview(stepId, Now);
            run.RecordMessage(review.Id, step.Role, AgentRole.Critic, MessageType.Handoff,
                $"İnceleme için gönderildi: {step.Title} (iterasyon {iteration})", Now);
            await CommitAsync(run, token).ConfigureAwait(false);

            var verdict = await _critic.ReviewAsync(
                new ReviewContext(
                    run.Id, review.Id, run.Goal, step.Role, step.Title, step.Instruction, markdown,
                    iteration, Math.Max(iteration, step.MaxRevisions + 1), _options.MinAcceptScore, runtime),
                token).ConfigureAwait(false);

            RecordThoughts(run, review.Id, AgentRole.Critic, verdict.Output.Reasoning);
            run.RecordUsage(review.Id, verdict.Model, verdict.Usage, verdict.LatencyMs, Now);
            var feedbackMarkdown = verdict.Output.ToFeedbackMarkdown();
            run.CompleteReview(review.Id, feedbackMarkdown, verdict.OutputJson, Now);
            run.RecordMessage(review.Id, AgentRole.Critic, step.Role, MessageType.Review, feedbackMarkdown, Now,
                verdict.OutputJson, verdict.Usage, verdict.LatencyMs);

            var accepted = verdict.Output.Verdict == ReviewVerdict.Approved && verdict.Output.Score >= _options.MinAcceptScore;

            // 3) Decide what happens next.
            if (accepted)
            {
                if (!step.RequiresHumanApproval)
                {
                    run.CompleteStep(stepId, Now);
                    await CommitAsync(run, token).ConfigureAwait(false);
                    return;
                }

                if (await HumanCheckpointAsync(run, stepId, token).ConfigureAwait(false))
                {
                    return;
                }

                feedbackSource = FeedbackSource.Human;
                iteration++;
                continue;
            }

            if (step.CanRequestRevision)
            {
                run.RequestRevision(stepId, feedbackMarkdown, Now);
                run.RecordMessage(stepId, AgentRole.System, step.Role, MessageType.System,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Critic revizyon istedi ({step.RevisionCount}/{step.MaxRevisions}). Görev {step.Role} ajanına geri gönderildi."),
                    Now);
                await CommitAsync(run, token).ConfigureAwait(false);
                feedbackSource = FeedbackSource.Critic;
                iteration++;
                continue;
            }

            // 4) Revision budget exhausted: the circuit breaker opens.
            var action = run.TripCircuitBreaker(stepId, Now);
            run.RecordMessage(stepId, AgentRole.System, null, MessageType.Warning,
                string.Create(CultureInfo.InvariantCulture,
                    $"Devre kesici açıldı: '{step.Title}' {step.MaxRevisions} revizyondan sonra hâlâ onaylanmadı. Uygulanan politika: {action}."),
                Now);

            switch (action)
            {
                case CircuitBreakerAction.FailWorkflow:
                    await CommitAsync(run, token).ConfigureAwait(false);
                    throw new CircuitBreakerOpenException(stepId, step.Title, step.RevisionCount);

                case CircuitBreakerAction.AcceptLastOutput when !step.RequiresHumanApproval:
                    run.CompleteStep(stepId, Now);
                    await CommitAsync(run, token).ConfigureAwait(false);
                    return;

                default:
                    // EscalateToHuman, or AcceptLastOutput on a step that needs approval anyway.
                    if (await HumanCheckpointAsync(run, stepId, token).ConfigureAwait(false))
                    {
                        return;
                    }

                    feedbackSource = FeedbackSource.Human;
                    iteration++;
                    continue;
            }
        }
    }

    /// <summary>
    /// Pauses the workflow for a human decision. Returns true when the step was approved,
    /// false when a revision was requested. Throws <see cref="WorkflowAbortedException"/> on abort.
    /// </summary>
    private async Task<bool> HumanCheckpointAsync(WorkflowRun run, Guid stepId, CancellationToken token)
    {
        var step = run.GetStep(stepId);
        using var ticket = _approvalGate.Open(run.Id, stepId);

        run.RequestHumanApproval(stepId, Now);
        run.RecordMessage(stepId, AgentRole.System, AgentRole.Human, MessageType.System,
            step.CircuitBreakerTripped
                ? $"Devre kesici sonrası insan kararı gerekiyor: '{step.Title}'. Onaylayın, geri bildirimle revize ettirin veya iş akışını durdurun."
                : $"İnsan onayı bekleniyor: '{step.Title}'. Onaylayın, geri bildirimle revize ettirin veya iş akışını durdurun.",
            Now);
        await CommitAsync(run, token).ConfigureAwait(false);

        var decision = await ticket.WaitAsync(_options.HumanApprovalTimeout, token).ConfigureAwait(false);

        // A revision that would exceed the human budget is treated as an approval of the last version.
        var effective = decision;
        if (decision.Decision == HumanDecision.Revise && !step.CanRequestHumanRevision)
        {
            run.RecordMessage(stepId, AgentRole.System, AgentRole.Human, MessageType.Warning,
                $"İnsan revizyon limiti ({step.MaxHumanRevisions}) doldu; son sürüm kabul edildi.", Now);
            effective = decision with { Decision = HumanDecision.Approve };
        }

        if (!string.IsNullOrWhiteSpace(effective.Feedback))
        {
            run.RecordMessage(stepId, effective.TimedOut ? AgentRole.System : AgentRole.Human, step.Role,
                MessageType.HumanFeedback, effective.Feedback!, Now);
        }

        run.ResolveHumanApproval(stepId, effective.Decision, effective.Feedback, Now);
        await CommitAsync(run, token).ConfigureAwait(false);

        return effective.Decision switch
        {
            HumanDecision.Approve => true,
            HumanDecision.Revise => false,
            _ => throw new WorkflowAbortedException(run.Id, run.FailureReason ?? "Aborted."),
        };
    }

    // ------------------------------------------------------------------ synthesis

    private async Task SynthesizeAsync(WorkflowRun run, AgentRuntime runtime, CancellationToken token)
    {
        var step = run.BeginSynthesis(Now);
        run.RecordMessage(step.Id, AgentRole.System, AgentRole.Orchestrator, MessageType.Handoff,
            "Tüm görevler tamamlandı. Çıktılar nihai rapor için Orchestrator'a devredildi.", Now);
        await CommitAsync(run, token).ConfigureAwait(false);

        var taskOutputs = run.GetExecutionOrder()
            .Select(t => new DependencyOutput(t.Role, t.Title, t.Output ?? string.Empty))
            .ToList();

        var result = await _orchestrator.SynthesizeAsync(new SynthesisContext(run.Id, step.Id, run.Goal, taskOutputs, runtime), token)
            .ConfigureAwait(false);

        run.RecordUsage(step.Id, result.Model, result.Usage, result.LatencyMs, Now);
        var markdown = result.Output.ToMarkdown();
        run.RecordMessage(step.Id, AgentRole.Orchestrator, AgentRole.Human, MessageType.Output, markdown, Now,
            result.OutputJson, result.Usage, result.LatencyMs);
        run.Complete(step.Id, markdown, result.OutputJson, Now);
        await CommitAsync(run, token).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ helpers

    private async Task CommitAsync(WorkflowRun run, CancellationToken token)
    {
        await _unitOfWork.SaveChangesAsync(token).ConfigureAwait(false);
        await _dispatcher.DispatchAsync(run, token).ConfigureAwait(false);
    }

    private void RecordThoughts(WorkflowRun run, Guid stepId, AgentRole role, IReadOnlyList<string> thoughts)
    {
        foreach (var thought in thoughts.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            run.RecordMessage(stepId, role, null, MessageType.Thought, thought.Trim(), Now);
        }
    }

    private static string RenderPlan(ExecutionPlanOutput plan)
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("## Yürütme Planı").AppendLine().AppendLine(plan.Summary.Trim()).AppendLine();
        builder.AppendLine("| # | Ajan | Görev | Bağımlılıklar | İnsan onayı |");
        builder.AppendLine("|---|------|-------|---------------|-------------|");
        foreach (var task in plan.Tasks)
        {
            var dependsOn = task.DependsOn.Count == 0 ? "—" : string.Join(", ", task.DependsOn);
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"| {task.Id} | {task.Role} | {task.Title.Replace("|", "/", StringComparison.Ordinal)} | {dependsOn} | {(task.RequiresHumanApproval ? "Evet" : "Hayır")} |");
        }

        return builder.ToString().Trim();
    }

    private static string DescribeFailure(Exception exception) => exception switch
    {
        StructuredOutputException e => $"{e.Role} ajanı şemaya uygun çıktı üretemedi ({e.SchemaName}): {string.Join("; ", e.Errors)}",
        CircuitBreakerOpenException e => e.Message,
        Abstractions.Llm.LlmProviderException e => $"LLM sağlayıcı hatası ({e.Provider}{(e.IsTransient ? ", geçici" : string.Empty)}): {e.Message}",
        Domain.Exceptions.DomainException e => $"İş kuralı ihlali: {e.Message}",
        _ => $"Beklenmeyen hata: {exception.Message}",
    };
}

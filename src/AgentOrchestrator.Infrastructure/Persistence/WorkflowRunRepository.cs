using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AgentOrchestrator.Infrastructure.Persistence;

public sealed class WorkflowRunRepository : IWorkflowRunRepository
{
    private static readonly WorkflowStatus[] TerminalStatuses =
    {
        WorkflowStatus.Completed,
        WorkflowStatus.Failed,
        WorkflowStatus.Cancelled,
    };

    private readonly AppDbContext _context;

    public WorkflowRunRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(WorkflowRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await _context.WorkflowRuns.AddAsync(run, cancellationToken).ConfigureAwait(false);
    }

    public Task<WorkflowRun?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        _context.WorkflowRuns
            .Include(r => r.Steps)
            .Include(r => r.Messages)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<WorkflowRun> Items, int TotalCount)> ListAsync(
        int page,
        int pageSize,
        WorkflowStatus? status,
        CancellationToken cancellationToken)
    {
        var query = _context.WorkflowRuns.AsNoTracking();
        if (status is { } filter)
        {
            query = query.Where(r => r.Status == filter);
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(r => r.Steps)
            .AsSplitQuery()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return (items, total);
    }

    public async Task<IReadOnlyList<AgentMessage>> GetMessagesAsync(
        Guid workflowRunId,
        long afterSequence,
        int limit,
        CancellationToken cancellationToken) =>
        await _context.AgentMessages
            .AsNoTracking()
            .Where(m => m.WorkflowRunId == workflowRunId && m.Sequence > afterSequence)
            .OrderBy(m => m.Sequence)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<Guid>> ListNonTerminalIdsAsync(CancellationToken cancellationToken) =>
        await _context.WorkflowRuns
            .AsNoTracking()
            .Where(r => !TerminalStatuses.Contains(r.Status))
            .OrderBy(r => r.CreatedAtUtc)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
}

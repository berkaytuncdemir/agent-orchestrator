using System.Collections.Concurrent;
using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.UnitTests.Fakes;

/// <summary>Repository + unit of work over a dictionary; aggregates are shared by reference.</summary>
public sealed class InMemoryWorkflowStore : IWorkflowRunRepository, IUnitOfWork
{
    private readonly ConcurrentDictionary<Guid, WorkflowRun> _runs = new();

    public int SaveCount { get; private set; }

    public Task AddAsync(WorkflowRun run, CancellationToken cancellationToken)
    {
        _runs[run.Id] = run;
        return Task.CompletedTask;
    }

    public Task<WorkflowRun?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_runs.TryGetValue(id, out var run) ? run : null);

    public Task<(IReadOnlyList<WorkflowRun> Items, int TotalCount)> ListAsync(int page, int pageSize, WorkflowStatus? status, CancellationToken cancellationToken)
    {
        var query = _runs.Values.Where(r => status is null || r.Status == status).OrderByDescending(r => r.CreatedAtUtc).ToList();
        IReadOnlyList<WorkflowRun> items = query.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult((items, query.Count));
    }

    public Task<IReadOnlyList<AgentMessage>> GetMessagesAsync(Guid workflowRunId, long afterSequence, int limit, CancellationToken cancellationToken)
    {
        IReadOnlyList<AgentMessage> messages = _runs.TryGetValue(workflowRunId, out var run)
            ? run.Messages.Where(m => m.Sequence > afterSequence).OrderBy(m => m.Sequence).Take(limit).ToList()
            : Array.Empty<AgentMessage>();
        return Task.FromResult(messages);
    }

    public Task<IReadOnlyList<Guid>> ListNonTerminalIdsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> ids = _runs.Values.Where(r => !r.IsTerminal).Select(r => r.Id).ToList();
        return Task.FromResult(ids);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SaveCount++;
        return Task.FromResult(1);
    }
}

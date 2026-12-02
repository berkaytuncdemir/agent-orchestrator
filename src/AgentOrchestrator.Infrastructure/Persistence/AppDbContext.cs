using AgentOrchestrator.Application.Abstractions.Persistence;
using AgentOrchestrator.Application.Common.Exceptions;
using AgentOrchestrator.Domain.Entities;
using AgentOrchestrator.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;

namespace AgentOrchestrator.Infrastructure.Persistence;

/// <summary>EF Core context for workflow history and agent logs (SQLite).</summary>
public sealed class AppDbContext : DbContext, IUnitOfWork
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<WorkflowRun> WorkflowRuns => Set<WorkflowRun>();

    public DbSet<AgentStep> AgentSteps => Set<AgentStep>();

    public DbSet<AgentMessage> AgentMessages => Set<AgentMessage>();

    /// <summary>
    /// The application's unit of work. Optimistic-concurrency failures are translated into
    /// <see cref="ConcurrencyConflictException"/> so the application layer never sees EF Core
    /// types. They are deliberately not retried: replaying a stale aggregate would be a lost update.
    /// </summary>
    async Task<int> IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("The workflow was modified concurrently. Reload and retry.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();

        // SQLite has no decimal type; store money as TEXT with full precision.
        configurationBuilder.Properties<decimal>().HaveConversion<string>();
    }
}

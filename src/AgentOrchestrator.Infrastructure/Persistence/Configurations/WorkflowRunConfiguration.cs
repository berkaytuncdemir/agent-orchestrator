using AgentOrchestrator.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class WorkflowRunConfiguration : IEntityTypeConfiguration<WorkflowRun>
{
    public void Configure(EntityTypeBuilder<WorkflowRun> builder)
    {
        builder.ToTable("WorkflowRuns");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.Goal).HasMaxLength(WorkflowRun.MaxGoalLength).IsRequired();
        builder.Property(r => r.Title).HasMaxLength(100).IsRequired();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(r => r.Provider).HasConversion<string>().HasMaxLength(32);
        builder.Property(r => r.Model).HasMaxLength(WorkflowRun.MaxModelLength).IsRequired();
        builder.Property(r => r.FinalOutput);
        builder.Property(r => r.FinalOutputJson);
        builder.Property(r => r.FailureReason).HasMaxLength(4_000);
        builder.Property(r => r.PendingApprovalStepId);
        builder.Property(r => r.TotalLatencyMs);
        builder.Property(r => r.LastMessageSequence);
        builder.Property(r => r.CreatedAtUtc);
        builder.Property(r => r.StartedAtUtc);
        builder.Property(r => r.CompletedAtUtc);
        builder.Property(r => r.CreatedBy).HasMaxLength(WorkflowRun.MaxCreatedByLength);
        builder.HasIndex(r => r.CreatedBy);

        // Incremented by every aggregate mutation: concurrent writers get a DbUpdateConcurrencyException.
        builder.Property(r => r.Version).IsConcurrencyToken();

        builder.ComplexProperty(r => r.Policy, policy =>
        {
            policy.Property(p => p.MaxRevisions).HasColumnName("Policy_MaxRevisions");
            policy.Property(p => p.RequireApprovalForArchitecture).HasColumnName("Policy_RequireApprovalForArchitecture");
            policy.Property(p => p.CircuitBreakerAction).HasColumnName("Policy_CircuitBreakerAction").HasConversion<string>().HasMaxLength(32);
            policy.Property(p => p.MaxHumanRevisions).HasColumnName("Policy_MaxHumanRevisions");
        });

        builder.ComplexProperty(r => r.TotalUsage, usage =>
        {
            usage.Property(u => u.PromptTokens).HasColumnName("Usage_PromptTokens");
            usage.Property(u => u.CompletionTokens).HasColumnName("Usage_CompletionTokens");
            usage.Property(u => u.EstimatedCostUsd).HasColumnName("Usage_EstimatedCostUsd");
        });

        builder.HasMany(r => r.Steps)
            .WithOne()
            .HasForeignKey(s => s.WorkflowRunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Steps).HasField("_steps").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(r => r.Messages)
            .WithOne()
            .HasForeignKey(m => m.WorkflowRunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Messages).HasField("_messages").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(r => r.DomainEvents);
        builder.Ignore(r => r.IsTerminal);
        builder.Ignore(r => r.PermittedTriggers);

        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => r.CreatedAtUtc);
    }
}

using AgentOrchestrator.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class AgentStepConfiguration : IEntityTypeConfiguration<AgentStep>
{
    public void Configure(EntityTypeBuilder<AgentStep> builder)
    {
        builder.ToTable("AgentSteps");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.WorkflowRunId).IsRequired();
        builder.Property(s => s.Sequence);
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.Role).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.Title).HasMaxLength(AgentStep.MaxTitleLength).IsRequired();
        builder.Property(s => s.Instruction).HasMaxLength(AgentStep.MaxInstructionLength).IsRequired();
        builder.Property(s => s.TaskKey).HasMaxLength(40);
        builder.Property(s => s.ParentStepId);
        builder.Property(s => s.Iteration);
        builder.Property(s => s.RequiresHumanApproval);
        builder.Property(s => s.RevisionCount);
        builder.Property(s => s.MaxRevisions);
        builder.Property(s => s.HumanRevisionCount);
        builder.Property(s => s.MaxHumanRevisions);
        builder.Property(s => s.CircuitBreakerTripped);
        builder.Property(s => s.AttemptCount);
        builder.Property(s => s.Output);
        builder.Property(s => s.OutputJson);
        builder.Property(s => s.LastFeedback);
        builder.Property(s => s.ErrorMessage).HasMaxLength(4_000);
        builder.Property(s => s.TotalLatencyMs);
        builder.Property(s => s.CreatedAtUtc);
        builder.Property(s => s.StartedAtUtc);
        builder.Property(s => s.CompletedAtUtc);

        // The dependency list is a primitive collection stored as a JSON array column.
        builder.Ignore(s => s.DependsOn);
        builder.PrimitiveCollection<List<Guid>>("_dependsOn")
            .HasColumnName("DependsOn")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.ComplexProperty(s => s.Usage, usage =>
        {
            usage.Property(u => u.PromptTokens).HasColumnName("Usage_PromptTokens");
            usage.Property(u => u.CompletionTokens).HasColumnName("Usage_CompletionTokens");
            usage.Property(u => u.EstimatedCostUsd).HasColumnName("Usage_EstimatedCostUsd");
        });

        builder.Ignore(s => s.DomainEvents);
        builder.Ignore(s => s.IsTerminal);
        builder.Ignore(s => s.CanRequestRevision);
        builder.Ignore(s => s.CanRequestHumanRevision);
        builder.Ignore(s => s.PermittedTriggers);

        builder.HasIndex(s => new { s.WorkflowRunId, s.Sequence }).IsUnique();
    }
}

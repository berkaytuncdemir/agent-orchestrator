using AgentOrchestrator.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class AgentMessageConfiguration : IEntityTypeConfiguration<AgentMessage>
{
    public void Configure(EntityTypeBuilder<AgentMessage> builder)
    {
        builder.ToTable("AgentMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();

        builder.Property(m => m.WorkflowRunId).IsRequired();
        builder.Property(m => m.Sequence);
        builder.Property(m => m.AgentStepId);
        builder.Property(m => m.FromRole).HasConversion<string>().HasMaxLength(32);
        builder.Property(m => m.ToRole).HasConversion<string>().HasMaxLength(32);
        builder.Property(m => m.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(m => m.Content).HasMaxLength(AgentMessage.MaxContentLength).IsRequired();
        builder.Property(m => m.PayloadJson);
        builder.Property(m => m.LatencyMs);
        builder.Property(m => m.CreatedAtUtc);

        builder.ComplexProperty(m => m.Usage, usage =>
        {
            usage.Property(u => u.PromptTokens).HasColumnName("Usage_PromptTokens");
            usage.Property(u => u.CompletionTokens).HasColumnName("Usage_CompletionTokens");
            usage.Property(u => u.EstimatedCostUsd).HasColumnName("Usage_EstimatedCostUsd");
        });

        builder.HasOne<AgentStep>()
            .WithMany()
            .HasForeignKey(m => m.AgentStepId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Ignore(m => m.DomainEvents);

        builder.HasIndex(m => new { m.WorkflowRunId, m.Sequence }).IsUnique();
    }
}

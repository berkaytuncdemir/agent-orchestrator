using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AgentOrchestrator.Infrastructure.Persistence.Converters;

/// <summary>
/// SQLite stores DateTime as text without a kind. Every timestamp in the domain is UTC, so values
/// are normalised on write and re-tagged as <see cref="DateTimeKind.Utc"/> on read.
/// </summary>
public sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(
            value => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime(),
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }
}

public sealed class NullableUtcDateTimeConverter : ValueConverter<DateTime?, DateTime?>
{
    public NullableUtcDateTimeConverter()
        : base(
            value => value.HasValue ? (value.Value.Kind == DateTimeKind.Utc ? value : value.Value.ToUniversalTime()) : value,
            value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value)
    {
    }
}

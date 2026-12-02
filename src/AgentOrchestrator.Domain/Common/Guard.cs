using AgentOrchestrator.Domain.Exceptions;

namespace AgentOrchestrator.Domain.Common;

/// <summary>Small set of invariant checks that throw <see cref="DomainException"/>.</summary>
public static class Guard
{
    public static string NotNullOrWhiteSpace(string? value, string name, int maxLength = int.MaxValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{name} must not be empty.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new DomainException($"{name} must be at most {maxLength} characters (was {trimmed.Length}).");
        }

        return trimmed;
    }

    public static int InRange(int value, int min, int max, string name)
    {
        if (value < min || value > max)
        {
            throw new DomainException($"{name} must be between {min} and {max} (was {value}).");
        }

        return value;
    }

    public static long NotNegative(long value, string name)
    {
        if (value < 0)
        {
            throw new DomainException($"{name} must not be negative (was {value}).");
        }

        return value;
    }

    public static DateTime Utc(DateTime value, string name)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new DomainException($"{name} must be a UTC timestamp.");
        }

        return value;
    }
}

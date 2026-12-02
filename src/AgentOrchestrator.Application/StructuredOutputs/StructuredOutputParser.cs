using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentOrchestrator.Application.StructuredOutputs;

public sealed record StructuredOutputParseResult<T>(T? Value, IReadOnlyList<string> Errors, string? NormalizedJson)
    where T : class
{
    public bool IsSuccess => Value is not null && Errors.Count == 0;
}

/// <summary>
/// Extracts, deserialises and validates JSON returned by a model. Tolerates Markdown code fences
/// and leading/trailing prose, which some models add even in JSON mode.
/// </summary>
public static class StructuredOutputParser
{
    public static JsonSerializerOptions SerializerOptions { get; } = CreateOptions();

    public static StructuredOutputParseResult<T> Parse<T>(string? raw, StructuredOutputValidationContext context)
        where T : class, IStructuredOutput
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Failure<T>("The response was empty.");
        }

        var json = ExtractJsonObject(raw);
        if (json is null)
        {
            return Failure<T>("The response did not contain a JSON object.");
        }

        T? value;
        try
        {
            value = JsonSerializer.Deserialize<T>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            var location = ex.Path is null ? string.Empty : $" at {ex.Path}";
            return Failure<T>($"Invalid JSON{location}: {ex.Message}");
        }

        if (value is null)
        {
            return Failure<T>("The JSON object was null.");
        }

        var errors = value.Validate(context);
        return new StructuredOutputParseResult<T>(errors.Count == 0 ? value : null, errors, JsonSerializer.Serialize(value, SerializerOptions));
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, SerializerOptions);

    /// <summary>Returns the outermost balanced JSON object in <paramref name="raw"/>, or null.</summary>
    internal static string? ExtractJsonObject(string raw)
    {
        var text = raw.Trim();
        var start = text.IndexOf('{', StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                    {
                        return text[start..(i + 1)];
                    }

                    break;
            }
        }

        return null;
    }

    private static StructuredOutputParseResult<T> Failure<T>(string error)
        where T : class =>
        new(null, new[] { error }, null);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
            WriteIndented = false,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

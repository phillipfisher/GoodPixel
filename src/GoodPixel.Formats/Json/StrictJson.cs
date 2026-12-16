using System.Globalization;
using System.Text.Json;

namespace GoodPixel.Formats.Json;

/// <summary>Strict JSON parsing: UTF-8, no comments/trailing commas, duplicate property names rejected.</summary>
public static class StrictJson
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 32,
        AllowDuplicateProperties = false,
    };

    public static JsonDocument Parse(ReadOnlyMemory<byte> utf8, long maxBytes)
    {
        if (utf8.Length > maxBytes)
        {
            throw new FormatValidationException(FormatError.ZipTooLarge, "JSON file is too large.");
        }

        try
        {
            var doc = JsonDocument.Parse(utf8, Options);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                throw new FormatValidationException(FormatError.JsonMalformed, "JSON root must be an object.");
            }

            return doc;
        }
        catch (JsonException ex) when (ex.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatValidationException(FormatError.JsonDuplicateKey, "JSON contains duplicate keys.", ex);
        }
        catch (JsonException ex)
        {
            throw new FormatValidationException(FormatError.JsonMalformed, "JSON is malformed.", ex);
        }
    }

    public static JsonElement Required(this JsonElement obj, string name, JsonValueKind kind)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            throw new FormatValidationException(FormatError.JsonFieldMissing, $"Missing required field '{name}'.");
        }

        if (value.ValueKind != kind && !(kind == JsonValueKind.True && value.ValueKind == JsonValueKind.False))
        {
            throw new FormatValidationException(FormatError.JsonFieldInvalid, $"Field '{name}' has the wrong type.");
        }

        return value;
    }

    public static string RequiredString(this JsonElement obj, string name) => obj.Required(name, JsonValueKind.String).GetString()!;

    public static bool RequiredBool(this JsonElement obj, string name) => obj.Required(name, JsonValueKind.True).GetBoolean();

    public static string? OptionalString(this JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new FormatValidationException(FormatError.JsonFieldInvalid, $"Field '{name}' must be a string.");
    }

    public static double RequiredFiniteNumber(this JsonElement obj, string name)
    {
        var value = obj.Required(name, JsonValueKind.Number);
        if (!value.TryGetDouble(out var d) || !double.IsFinite(d))
        {
            throw new FormatValidationException(FormatError.JsonFieldInvalid, $"Field '{name}' must be a finite number.");
        }

        return d;
    }

    public static long RequiredInteger(this JsonElement obj, string name)
    {
        var value = obj.Required(name, JsonValueKind.Number);
        return value.TryGetInt64(out var l)
            ? l
            : throw new FormatValidationException(FormatError.JsonFieldInvalid, $"Field '{name}' must be an integer.");
    }

    /// <summary>Parses "M.N" and returns (major, minor).</summary>
    public static (int Major, int Minor) ParseVersion(string text)
    {
        var parts = text.Split('.');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            throw new FormatValidationException(FormatError.UnsupportedVersion, $"Invalid format version '{text}'.");
        }

        return (major, minor);
    }

    /// <summary>Parses a canonical hyphenated UUID case-insensitively.</summary>
    public static Guid ParseUuid(string text)
    {
        if (text.Length != 36 || !Guid.TryParseExact(text, "D", out var id) || id == Guid.Empty)
        {
            throw new FormatValidationException(FormatError.InvalidPuzzleId, "Invalid puzzle ID.");
        }

        return id;
    }

    public static string FormatUuid(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>Accepts YYYY-MM-DD (midnight UTC) or an ISO 8601 instant in UTC (Z or +00:00).</summary>
    public static DateTimeOffset ParseUtcDate(string text, out bool dateOnly)
    {
        dateOnly = false;
        if (text.Length == 10 && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            dateOnly = true;
            return new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }

        string[] formats =
        [
            "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
            "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        ];
        if (DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto)
            && dto.Offset == TimeSpan.Zero)
        {
            return dto;
        }

        throw new FormatValidationException(FormatError.InvalidDate, $"Invalid UTC date '{text}'.");
    }

    public static string FormatUtcInstant(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

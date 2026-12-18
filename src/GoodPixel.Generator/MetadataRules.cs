using System.Globalization;
using System.Text;

namespace GoodPixel.Generator;

/// <summary>Normalised, validated puzzle metadata suitable for publication.</summary>
public sealed record NormalizedMetadata(string Name, string Category, IReadOnlyList<string> Tags);

/// <summary>
/// Metadata rules for generated puzzles (stricter than the reader, which only requires non-empty values):
/// whitespace collapsed, control characters rejected, Name 1-80, Category 1-40, at most 20 unique tags of 1-32 characters
/// (lowercased, duplicates removed case-insensitively, original order kept).
/// </summary>
public static class MetadataRules
{
    public const int MaxNameLength = 80;
    public const int MaxCategoryLength = 40;
    public const int MaxTags = 20;
    public const int MaxTagLength = 32;

    public static NormalizedMetadata Normalize(string? name, string? category, IEnumerable<string>? tags)
    {
        var n = Clean(name, "name", MaxNameLength);
        var c = Clean(category, "category", MaxCategoryLength);
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in tags ?? [])
        {
            var t = Clean(raw, "tags", MaxTagLength).ToLower(CultureInfo.InvariantCulture);
            if (seen.Add(t))
            {
                list.Add(t);
            }
        }

        if (list.Count > MaxTags)
        {
            throw GeneratorException.Options("metadata.too_many_tags", $"At most {MaxTags} tags are allowed.", "tags");
        }

        return new NormalizedMetadata(n, c, list);
    }

    /// <summary>Splits a comma-separated tag list (CLI form).</summary>
    public static IReadOnlyList<string> SplitTags(IEnumerable<string>? values)
    {
        var result = new List<string>();
        foreach (var v in values ?? [])
        {
            foreach (var part in v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                result.Add(part);
            }
        }

        return result;
    }

    /// <summary>Category comparison key (case, accent and punctuation insensitive) used for collisions and folders.</summary>
    public static string CategoryKey(string category) => Names.Slug(category, MaxCategoryLength);

    private static string Clean(string? value, string field, int max)
    {
        if (value is null)
        {
            throw GeneratorException.Options($"metadata.{field}_missing", $"'{field}' is required.", field);
        }

        var sb = new StringBuilder(value.Length);
        var space = false;
        foreach (var ch in value.Normalize(NormalizationForm.FormC))
        {
            if (char.IsWhiteSpace(ch))
            {
                space = sb.Length > 0;
                continue;
            }

            if (char.IsControl(ch) || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.Format)
            {
                throw GeneratorException.Options($"metadata.{field}_invalid", $"'{field}' contains control or formatting characters.", field);
            }

            if (space)
            {
                sb.Append(' ');
                space = false;
            }

            sb.Append(ch);
        }

        var s = sb.ToString();
        if (s.Length == 0)
        {
            throw GeneratorException.Options($"metadata.{field}_missing", $"'{field}' must not be empty.", field);
        }

        if (new StringInfo(s).LengthInTextElements > max)
        {
            throw GeneratorException.Options($"metadata.{field}_too_long", $"'{field}' must be at most {max} characters.", field);
        }

        return s;
    }
}

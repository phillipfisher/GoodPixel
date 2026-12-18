using System.Text.Json;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Generator.Content;

public enum WithdrawalAction
{
    /// <summary>Hide from discovery; existing local progress and copies are kept.</summary>
    Retire,

    /// <summary>Remove from discovery and from devices (rights, safety or legal problems).</summary>
    Revoke,

    /// <summary>Undo an earlier retire/revoke.</summary>
    Reinstate,
}

public sealed record WithdrawalEntry(long Sequence, Guid PuzzleId, WithdrawalAction Action, string Date, string? Reason);

/// <summary>
/// The content repository's <c>withdrawn.json</c>. Entries are append-only with strictly increasing <c>sequence</c>;
/// the highest-sequence entry for a UUID determines its state. Deleting a package file is never a withdrawal.
/// </summary>
public sealed class WithdrawalList
{
    public const string FileName = "withdrawn.json";
    public const string Version = "1.0";
    private const int MaxBytes = 4 * 1024 * 1024;

    private WithdrawalList(IReadOnlyList<WithdrawalEntry> entries) => Entries = entries;

    public IReadOnlyList<WithdrawalEntry> Entries { get; }

    public static WithdrawalList Empty { get; } = new([]);

    /// <summary>Latest action for an ID, or null when it was never withdrawn.</summary>
    public WithdrawalAction? StateOf(Guid id)
    {
        WithdrawalAction? state = null;
        foreach (var e in Entries)
        {
            if (e.PuzzleId == id)
            {
                state = e.Action;
            }
        }

        return state;
    }

    public bool IsWithdrawn(Guid id) => StateOf(id) is WithdrawalAction.Retire or WithdrawalAction.Revoke;

    public static WithdrawalList Load(string path)
    {
        if (!File.Exists(path))
        {
            return Empty;
        }

        return Parse(File.ReadAllBytes(path), path);
    }

    public static WithdrawalList Parse(byte[] utf8, string path)
    {
        try
        {
            using var doc = StrictJson.Parse(utf8, MaxBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Bad("withdrawn.json must be an object.", path);
            }

            foreach (var p in root.EnumerateObject())
            {
                if (p.Name is not ("version" or "entries" or "$schema"))
                {
                    throw Bad($"Unknown field '{p.Name}'.", path);
                }
            }

            if (StrictJson.ParseVersion(root.RequiredString("version")).Major != 1)
            {
                throw Bad("Unsupported withdrawn.json version.", path);
            }

            var entries = new List<WithdrawalEntry>();
            long last = 0;
            foreach (var e in root.Required("entries", JsonValueKind.Array).EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object)
                {
                    throw Bad("Each entry must be an object.", path);
                }

                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name is not ("sequence" or "puzzleId" or "action" or "date" or "reason"))
                    {
                        throw Bad($"Unknown entry field '{p.Name}'.", path);
                    }
                }

                var seq = e.RequiredInteger("sequence");
                if (seq <= last)
                {
                    throw Bad($"sequence values must be strictly increasing ({seq} after {last}).", path);
                }

                last = seq;
                var action = e.RequiredString("action") switch
                {
                    "retire" => WithdrawalAction.Retire,
                    "revoke" => WithdrawalAction.Revoke,
                    "reinstate" => WithdrawalAction.Reinstate,
                    var other => throw Bad($"Unknown action '{other}' (retire, revoke or reinstate).", path),
                };
                var date = e.RequiredString("date");
                StrictJson.ParseUtcDate(date, out _);
                entries.Add(new WithdrawalEntry(seq, StrictJson.ParseUuid(e.RequiredString("puzzleId")), action, date, e.OptionalString("reason")));
            }

            return new WithdrawalList(entries);
        }
        catch (FormatValidationException ex)
        {
            throw Bad(ex.Message, path);
        }
    }

    private static GeneratorException Bad(string message, string path) =>
        new(ErrorKind.Validation, "content.withdrawn_invalid", "withdrawn.json: " + message, path, "withdrawn.json", "Fix withdrawn.json; entries are append-only with increasing sequence numbers.");
}

/// <summary>Optional <c>categories.json</c>: when present, only listed categories may be staged.</summary>
public sealed class CategoryList
{
    public const string FileName = "categories.json";

    private CategoryList(IReadOnlyList<string> categories) => Categories = categories;

    public IReadOnlyList<string> Categories { get; }

    public bool Allows(string category)
    {
        var key = MetadataRules.CategoryKey(category);
        return Categories.Any(c => MetadataRules.CategoryKey(c) == key);
    }

    public static CategoryList? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = StrictJson.Parse(File.ReadAllBytes(path), 1024 * 1024);
            var root = doc.RootElement;
            if (StrictJson.ParseVersion(root.RequiredString("version")).Major != 1)
            {
                throw new FormatValidationException(FormatError.UnsupportedVersion, "Unsupported categories.json version.");
            }

            var list = new List<string>();
            foreach (var c in root.Required("categories", JsonValueKind.Array).EnumerateArray())
            {
                list.Add(c.ValueKind == JsonValueKind.String ? c.GetString()! : throw new FormatValidationException(FormatError.JsonFieldInvalid, "Categories must be strings."));
            }

            return new CategoryList(list);
        }
        catch (FormatValidationException ex)
        {
            throw new GeneratorException(ErrorKind.Validation, "content.categories_invalid", "categories.json: " + ex.Message, path, "categories.json");
        }
    }
}

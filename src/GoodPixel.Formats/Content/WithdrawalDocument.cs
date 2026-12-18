using System.Text.Json;
using GoodPixel.Formats.Json;

namespace GoodPixel.Formats.Content;

/// <summary>Withdrawal actions recorded in the content repository's <c>withdrawn.json</c>.</summary>
public enum WithdrawalAction
{
    /// <summary>Hide from discovery; existing local copies and progress are kept.</summary>
    Retire,

    /// <summary>Remove from discovery and from devices (rights, safety or legal problems); deletes package and progress.</summary>
    Revoke,

    /// <summary>Undo an earlier retire/revoke.</summary>
    Reinstate,
}

/// <summary>One append-only entry of <c>withdrawn.json</c>.</summary>
/// <param name="Sequence">Strictly increasing across the whole file.</param>
/// <param name="PuzzleId">Target puzzle UUID.</param>
/// <param name="Action">Action.</param>
/// <param name="Date">UTC date or instant text.</param>
/// <param name="Reason">Optional human-readable reason.</param>
public sealed record WithdrawalEntry(long Sequence, Guid PuzzleId, WithdrawalAction Action, string Date, string? Reason);

/// <summary>
/// Strict parser for the official content repository's <c>withdrawn.json</c>, shared by the app and the generator.
/// Entries are append-only with strictly increasing <c>sequence</c>; the highest-sequence entry for a UUID decides its
/// state. Deleting a package file from the repository is never a withdrawal.
/// </summary>
public sealed class WithdrawalDocument
{
    /// <summary>File name at the repository root.</summary>
    public const string FileName = "withdrawn.json";

    /// <summary>Version written by tools.</summary>
    public const string CurrentVersion = "1.0";

    /// <summary>Maximum accepted file size.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>Largest accepted sequence (exactly representable in IEEE doubles).</summary>
    public const long MaxSequence = (1L << 53) - 1;

    private WithdrawalDocument(IReadOnlyList<WithdrawalEntry> entries) => Entries = entries;

    /// <summary>Entries in file order (ascending sequence).</summary>
    public IReadOnlyList<WithdrawalEntry> Entries { get; }

    /// <summary>A document with no entries.</summary>
    public static WithdrawalDocument Empty { get; } = new([]);

    /// <summary>Latest action for an ID, or null when it was never listed.</summary>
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

    /// <summary>True when the latest entry for the ID is retire or revoke.</summary>
    public bool IsWithdrawn(Guid id) => StateOf(id) is WithdrawalAction.Retire or WithdrawalAction.Revoke;

    /// <summary>
    /// Parses strictly: UTF-8 without BOM, no duplicate keys, version major 1, no unknown fields, canonical UUIDs,
    /// known actions, valid dates and 1 &lt;= sequence &lt;= 2^53-1 strictly increasing.
    /// </summary>
    /// <exception cref="FormatValidationException">The document is invalid.</exception>
    public static WithdrawalDocument Parse(ReadOnlyMemory<byte> utf8)
    {
        using var doc = StrictJson.Parse(utf8, MaxBytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Bad("withdrawn.json must be an object.");
        }

        foreach (var p in root.EnumerateObject())
        {
            if (p.Name is not ("version" or "entries" or "$schema"))
            {
                throw Bad($"Unknown field '{p.Name}'.");
            }
        }

        if (StrictJson.ParseVersion(root.RequiredString("version")).Major != 1)
        {
            throw new FormatValidationException(FormatError.UnsupportedVersion, "Unsupported withdrawn.json version.");
        }

        var entries = new List<WithdrawalEntry>();
        long last = 0;
        foreach (var e in root.Required("entries", JsonValueKind.Array).EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object)
            {
                throw Bad("Each entry must be an object.");
            }

            foreach (var p in e.EnumerateObject())
            {
                if (p.Name is not ("sequence" or "puzzleId" or "action" or "date" or "reason"))
                {
                    throw Bad($"Unknown entry field '{p.Name}'.");
                }
            }

            var seq = e.RequiredInteger("sequence");
            if (seq <= last || seq > MaxSequence)
            {
                throw Bad($"sequence values must be strictly increasing and at most 2^53-1 ({seq} after {last}).");
            }

            last = seq;
            var action = e.RequiredString("action") switch
            {
                "retire" => WithdrawalAction.Retire,
                "revoke" => WithdrawalAction.Revoke,
                "reinstate" => WithdrawalAction.Reinstate,
                var other => throw Bad($"Unknown action '{other}' (retire, revoke or reinstate)."),
            };
            var date = e.RequiredString("date");
            StrictJson.ParseUtcDate(date, out _);
            entries.Add(new WithdrawalEntry(seq, StrictJson.ParseUuid(e.RequiredString("puzzleId")), action, date, e.OptionalString("reason")));
        }

        return new WithdrawalDocument(entries);
    }

    private static FormatValidationException Bad(string message) => new(FormatError.JsonFieldInvalid, message);
}

using System.Text.Json;
using GoodPixel.Core.Library;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Storage.Library;

public enum PuzzleStorageSource
{
    Bundled,
    Downloaded,
    Personal,
}

/// <summary>One derived index row. Rebuildable from packages and progress; never authoritative for completion.</summary>
public sealed record IndexEntry
{
    public required Guid PuzzleId { get; init; }

    public required string PackageHash { get; init; }

    public required PuzzleStorageSource Source { get; init; }

    /// <summary>Bundled asset name, or empty for files in app storage.</summary>
    public string AssetName { get; init; } = string.Empty;

    public required string Title { get; init; }

    public required string Category { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public required DateTimeOffset DatePublished { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int PlayableCount { get; init; }

    public required int ColorCount { get; init; }

    public long PackageBytes { get; init; }

    public DateTimeOffset AddedAt { get; init; }

    public bool HasProgress { get; init; }

    public int CorrectCount { get; init; }

    public DateTimeOffset? LastPlayed { get; init; }

    public PuzzleSource ToPuzzleSource() => Source switch
    {
        PuzzleStorageSource.Downloaded => PuzzleSource.Downloaded,
        PuzzleStorageSource.Personal => PuzzleSource.Personal,
        _ => PuzzleSource.Bundled,
    };
}

internal static class IndexCodec
{
    public const int Version = 1;

    public static byte[] Write(IEnumerable<IndexEntry> entries)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", Version);
            w.WriteStartArray("entries");
            foreach (var e in entries.OrderBy(e => e.PuzzleId))
            {
                w.WriteStartObject();
                w.WriteString("id", StrictJson.FormatUuid(e.PuzzleId));
                w.WriteString("hash", e.PackageHash);
                w.WriteNumber("source", (int)e.Source);
                w.WriteString("asset", e.AssetName);
                w.WriteString("title", e.Title);
                w.WriteString("category", e.Category);
                w.WriteStartArray("tags");
                foreach (var t in e.Tags)
                {
                    w.WriteStringValue(t);
                }

                w.WriteEndArray();
                w.WriteString("published", StrictJson.FormatUtcInstant(e.DatePublished));
                w.WriteNumber("w", e.Width);
                w.WriteNumber("h", e.Height);
                w.WriteNumber("n", e.PlayableCount);
                w.WriteNumber("k", e.ColorCount);
                w.WriteNumber("bytes", e.PackageBytes);
                w.WriteString("added", StrictJson.FormatUtcInstant(e.AddedAt));
                w.WriteBoolean("hasProgress", e.HasProgress);
                w.WriteNumber("correct", e.CorrectCount);
                if (e.LastPlayed is { } lp)
                {
                    w.WriteString("lastPlayed", StrictJson.FormatUtcInstant(lp));
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <summary>Returns null when the index is missing, unreadable or from another schema (it is then rebuilt).</summary>
    public static List<IndexEntry>? Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = StrictJson.Parse(File.ReadAllBytes(path), 256L * 1024 * 1024);
            var root = doc.RootElement;
            if (root.RequiredInteger("schema") != Version)
            {
                return null;
            }

            var list = new List<IndexEntry>();
            foreach (var e in root.Required("entries", JsonValueKind.Array).EnumerateArray())
            {
                var source = (PuzzleStorageSource)(int)e.RequiredInteger("source");
                if (!Enum.IsDefined(source))
                {
                    return null;
                }

                var lastPlayed = e.OptionalString("lastPlayed");
                list.Add(new IndexEntry
                {
                    PuzzleId = StrictJson.ParseUuid(e.RequiredString("id")),
                    PackageHash = e.RequiredString("hash"),
                    Source = source,
                    AssetName = e.RequiredString("asset"),
                    Title = e.RequiredString("title"),
                    Category = e.RequiredString("category"),
                    Tags = e.Required("tags", JsonValueKind.Array).EnumerateArray().Select(t => t.GetString() ?? string.Empty).ToArray(),
                    DatePublished = StrictJson.ParseUtcDate(e.RequiredString("published"), out _),
                    Width = checked((int)e.RequiredInteger("w")),
                    Height = checked((int)e.RequiredInteger("h")),
                    PlayableCount = checked((int)e.RequiredInteger("n")),
                    ColorCount = checked((int)e.RequiredInteger("k")),
                    PackageBytes = e.RequiredInteger("bytes"),
                    AddedAt = StrictJson.ParseUtcDate(e.RequiredString("added"), out _),
                    HasProgress = e.RequiredBool("hasProgress"),
                    CorrectCount = checked((int)e.RequiredInteger("correct")),
                    LastPlayed = lastPlayed is null ? null : StrictJson.ParseUtcDate(lastPlayed, out _),
                });
            }

            return list;
        }
        catch (FormatValidationException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or OverflowException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>Per-puzzle official content state (verified Arweave provenance and withdrawal events).</summary>
public sealed record OfficialRecord
{
    public required Guid PuzzleId { get; init; }

    public string? TransactionId { get; init; }

    public bool Retired { get; init; }

    public bool Revoked { get; init; }

    /// <summary>Sequence of the most recent verified notice applied to this puzzle.</summary>
    public long LastNoticeSequence { get; init; }

    /// <summary>Transaction of the most recent accepted notice, when one was applied.</summary>
    public string? NoticeTransactionId { get; init; }

    /// <summary>Confirming block height of the most recent accepted notice.</summary>
    public long NoticeBlockHeight { get; init; }
}

public sealed record OfficialState
{
    public IReadOnlyDictionary<Guid, OfficialRecord> Records { get; init; } = new Dictionary<Guid, OfficialRecord>();

    public long LastNoticeSequence { get; init; }

    public DateTimeOffset? LastSuccessfulCheck { get; init; }

    public DateTimeOffset? LastCheckAttempt { get; init; }

    /// <summary>Arweave transactions fully processed (stored, deduplicated or permanently rejected).</summary>
    public IReadOnlySet<string> HandledTransactions { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    public bool IsRevoked(Guid id) => Records.TryGetValue(id, out var r) && r.Revoked;

    public bool IsRetired(Guid id) => Records.TryGetValue(id, out var r) && r.Retired;
}

internal static class OfficialStateCodec
{
    public static byte[] Write(OfficialState s)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", 1);
            w.WriteNumber("lastNoticeSequence", s.LastNoticeSequence);
            if (s.LastSuccessfulCheck is { } c)
            {
                w.WriteString("lastSuccessfulCheck", StrictJson.FormatUtcInstant(c));
            }

            if (s.LastCheckAttempt is { } a)
            {
                w.WriteString("lastCheckAttempt", StrictJson.FormatUtcInstant(a));
            }

            w.WriteStartArray("handled");
            foreach (var tx in s.HandledTransactions.Order(StringComparer.Ordinal))
            {
                w.WriteStringValue(tx);
            }

            w.WriteEndArray();

            w.WriteStartArray("records");
            foreach (var r in s.Records.Values.OrderBy(r => r.PuzzleId))
            {
                w.WriteStartObject();
                w.WriteString("id", StrictJson.FormatUuid(r.PuzzleId));
                if (r.TransactionId is not null)
                {
                    w.WriteString("tx", r.TransactionId);
                }

                w.WriteBoolean("retired", r.Retired);
                w.WriteBoolean("revoked", r.Revoked);
                w.WriteNumber("seq", r.LastNoticeSequence);
                if (r.NoticeTransactionId is not null)
                {
                    w.WriteString("noticeTx", r.NoticeTransactionId);
                    w.WriteNumber("noticeBlock", r.NoticeBlockHeight);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    public static OfficialState Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new OfficialState();
            }

            using var doc = StrictJson.Parse(File.ReadAllBytes(path), 64L * 1024 * 1024);
            var root = doc.RootElement;
            var records = new Dictionary<Guid, OfficialRecord>();
            foreach (var e in root.Required("records", JsonValueKind.Array).EnumerateArray())
            {
                var id = StrictJson.ParseUuid(e.RequiredString("id"));
                records[id] = new OfficialRecord
                {
                    PuzzleId = id,
                    TransactionId = e.OptionalString("tx"),
                    Retired = e.RequiredBool("retired"),
                    Revoked = e.RequiredBool("revoked"),
                    LastNoticeSequence = e.RequiredInteger("seq"),
                    NoticeTransactionId = e.OptionalString("noticeTx"),
                    NoticeBlockHeight = e.TryGetProperty("noticeBlock", out var nb) && nb.ValueKind == JsonValueKind.Number ? nb.GetInt64() : 0,
                };
            }

            var handled = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("handled", out var h) && h.ValueKind == JsonValueKind.Array)
            {
                foreach (var tx in h.EnumerateArray())
                {
                    if (tx.ValueKind == JsonValueKind.String && tx.GetString() is { Length: > 0 and <= 64 } s)
                    {
                        handled.Add(s);
                    }
                }
            }

            var check = root.OptionalString("lastSuccessfulCheck");
            var attempt = root.OptionalString("lastCheckAttempt");
            return new OfficialState
            {
                Records = records,
                LastNoticeSequence = root.RequiredInteger("lastNoticeSequence"),
                LastSuccessfulCheck = check is null ? null : StrictJson.ParseUtcDate(check, out _),
                LastCheckAttempt = attempt is null ? null : StrictJson.ParseUtcDate(attempt, out _),
                HandledTransactions = handled,
            };
        }
        catch (FormatValidationException)
        {
            // A damaged file must never silently un-revoke; callers treat this as "no records" but the file is kept
            // and the next verified notice sync rebuilds authoritative state.
            return new OfficialState();
        }
        catch (IOException)
        {
            return new OfficialState();
        }
    }
}

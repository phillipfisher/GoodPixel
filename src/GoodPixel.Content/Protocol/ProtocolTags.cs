using System.Diagnostics.CodeAnalysis;
using GoodPixel.Content.Transactions;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Content.Protocol;

/// <summary>Good Pixel protocol transaction kinds (<c>GoodPixel-Type</c> tag).</summary>
public enum ContentKind
{
    /// <summary>Data is an exact <c>.goodpixel</c> ZIP package.</summary>
    Puzzle,

    /// <summary>Data is a retire or revoke notice.</summary>
    Withdraw,

    /// <summary>Data is a reinstate notice.</summary>
    Reinstate,
}

/// <summary>Validated Good Pixel protocol tags of a transaction.</summary>
/// <param name="Kind">Transaction kind.</param>
/// <param name="PuzzleId">Signed <c>GoodPixel-Puzzle-Id</c>.</param>
/// <param name="ContentType">Signed <c>Content-Type</c>.</param>
/// <param name="PackageSha256">Optional signed <c>GoodPixel-Package-Sha256</c> (lowercase hex) for puzzles.</param>
public sealed record ProtocolTags(ContentKind Kind, Guid PuzzleId, string ContentType, string? PackageSha256);

/// <summary>
/// Protocol v1 tag names and validation. Required tags must each appear exactly once:
/// <c>App-Name: GoodPixel</c>, <c>GoodPixel-Protocol: 1</c>, <c>GoodPixel-Type: Puzzle|Withdraw|Reinstate</c>,
/// <c>Content-Type: application/zip</c> (Puzzle) or <c>application/json</c> (notices), <c>GoodPixel-Puzzle-Id: &lt;uuid&gt;</c>.
/// </summary>
public static class ProtocolTagNames
{
    /// <summary>Tag <c>App-Name</c>.</summary>
    public const string AppName = "App-Name";

    /// <summary>Required value of <see cref="AppName"/>.</summary>
    public const string AppNameValue = "GoodPixel";

    /// <summary>Tag <c>GoodPixel-Protocol</c>.</summary>
    public const string Protocol = "GoodPixel-Protocol";

    /// <summary>Supported protocol version.</summary>
    public const string ProtocolValue = "1";

    /// <summary>Tag <c>GoodPixel-Type</c>.</summary>
    public const string Type = "GoodPixel-Type";

    /// <summary>Tag <c>Content-Type</c>.</summary>
    public const string ContentType = "Content-Type";

    /// <summary>Tag <c>GoodPixel-Puzzle-Id</c>.</summary>
    public const string PuzzleId = "GoodPixel-Puzzle-Id";

    /// <summary>Optional tag <c>GoodPixel-Package-Sha256</c> (puzzles only).</summary>
    public const string PackageSha256 = "GoodPixel-Package-Sha256";

    /// <summary>Content type of puzzle packages.</summary>
    public const string ZipContentType = "application/zip";

    /// <summary>Content type of notices.</summary>
    public const string JsonContentType = "application/json";

    /// <summary>Parses a <c>GoodPixel-Type</c> value.</summary>
    public static bool TryParseKind(string? value, out ContentKind kind)
    {
        switch (value)
        {
            case "Puzzle": kind = ContentKind.Puzzle; return true;
            case "Withdraw": kind = ContentKind.Withdraw; return true;
            case "Reinstate": kind = ContentKind.Reinstate; return true;
            default: kind = default; return false;
        }
    }

    /// <summary>Validates and extracts the protocol tags of a transaction.</summary>
    public static bool TryRead(ArweaveTransaction transaction, [NotNullWhen(true)] out ProtocolTags? tags)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        tags = null;
        if (transaction.GetSingleTag(AppName) != AppNameValue
            || transaction.GetSingleTag(Protocol) != ProtocolValue
            || !TryParseKind(transaction.GetSingleTag(Type), out var kind)
            || transaction.GetSingleTag(ContentType) is not { } contentType
            || transaction.GetSingleTag(PuzzleId) is not { } idText)
        {
            return false;
        }

        Guid id;
        try
        {
            id = StrictJson.ParseUuid(idText);
        }
        catch (FormatValidationException)
        {
            return false;
        }

        var expectedType = kind == ContentKind.Puzzle ? ZipContentType : JsonContentType;
        if (!string.Equals(contentType, expectedType, StringComparison.Ordinal))
        {
            return false;
        }

        string? sha = null;
        var shaCount = transaction.CountTag(PackageSha256);
        if (shaCount > 1 || (shaCount == 1 && kind != ContentKind.Puzzle))
        {
            return false;
        }

        if (shaCount == 1)
        {
            sha = transaction.GetSingleTag(PackageSha256);
            if (sha is null || !IsSha256Hex(sha))
            {
                return false;
            }
        }

        tags = new ProtocolTags(kind, id, contentType, sha);
        return true;
    }

    /// <summary>True for 64 lowercase hex characters.</summary>
    public static bool IsSha256Hex(string value) =>
        value is { Length: 64 } && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}

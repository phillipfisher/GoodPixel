using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Content.Protocol;

/// <summary>Lifecycle notice actions.</summary>
public enum NoticeAction
{
    /// <summary>Hide from Discover; started artwork may continue; no new starts.</summary>
    Retire,

    /// <summary>Remove from all sections; the package and the player's progress are deleted (owner decision 6.5).</summary>
    Revoke,

    /// <summary>Restore availability (a later sequence than the withdrawal).</summary>
    Reinstate,
}

/// <summary>A parsed lifecycle notice (data of a <c>Withdraw</c>/<c>Reinstate</c> transaction).</summary>
/// <param name="Version">Notice format version, e.g. "1.0".</param>
/// <param name="PuzzleId">Target puzzle UUID.</param>
/// <param name="Action">Action.</param>
/// <param name="Sequence">Positive per-puzzle monotonic sequence number.</param>
/// <param name="PackageSha256">Optional target package SHA-256 (lowercase hex).</param>
/// <param name="PackageTransactionId">Optional target package transaction ID.</param>
public sealed record ContentNotice(
    string Version,
    Guid PuzzleId,
    NoticeAction Action,
    long Sequence,
    string? PackageSha256,
    string? PackageTransactionId)
{
    /// <summary>Maximum accepted notice size.</summary>
    public const int MaxBytes = 16 * 1024;

    /// <summary>Largest accepted sequence (exactly representable in IEEE doubles for interoperability).</summary>
    public const long MaxSequence = (1L << 53) - 1;

    /// <summary>
    /// Parses notice JSON strictly: UTF-8, no duplicate keys, <c>version</c> major 1, canonical UUID, known action,
    /// integer 1 &lt;= sequence &lt;= 2^53-1, optional <c>packageSha256</c> and <c>packageTxId</c>. Unknown properties are ignored.
    /// </summary>
    public static bool TryParse(ReadOnlyMemory<byte> utf8Json, [NotNullWhen(true)] out ContentNotice? notice)
    {
        notice = null;
        try
        {
            using var doc = StrictJson.Parse(utf8Json, MaxBytes);
            var root = doc.RootElement;
            var version = root.RequiredString("version");
            if (StrictJson.ParseVersion(version).Major != 1)
            {
                return false;
            }

            var id = StrictJson.ParseUuid(root.RequiredString("puzzleId"));
            NoticeAction action;
            switch (root.RequiredString("action"))
            {
                case "retire": action = NoticeAction.Retire; break;
                case "revoke": action = NoticeAction.Revoke; break;
                case "reinstate": action = NoticeAction.Reinstate; break;
                default: return false;
            }

            var sequenceElement = root.Required("sequence", JsonValueKind.Number);
            if (!sequenceElement.TryGetInt64(out var sequence) || sequence < 1 || sequence > MaxSequence)
            {
                return false;
            }

            var sha = root.OptionalString("packageSha256");
            if (sha is not null && !ProtocolTagNames.IsSha256Hex(sha))
            {
                return false;
            }

            var txId = root.OptionalString("packageTxId");
            if (txId is not null && (!Base64Url.TryDecode(txId, out var txBytes) || txBytes.Length != 32))
            {
                return false;
            }

            notice = new ContentNotice(version, id, action, sequence, sha, txId);
            return true;
        }
        catch (FormatValidationException)
        {
            return false;
        }
    }

    /// <summary>The <c>GoodPixel-Type</c> a transaction carrying this notice must have.</summary>
    public ContentKind RequiredKind => Action == NoticeAction.Reinstate ? ContentKind.Reinstate : ContentKind.Withdraw;
}

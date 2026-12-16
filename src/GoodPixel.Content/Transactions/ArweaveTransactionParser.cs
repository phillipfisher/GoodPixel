using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using GoodPixel.Content.Crypto;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Content.Transactions;

/// <summary>
/// Strict, bounded parser for the gateway <c>GET /tx/{id}</c> JSON envelope (format 2). Unknown properties
/// (e.g. <c>data</c>, <c>data_tree</c>) are ignored; all signed fields are required and canonical.
/// </summary>
public static class ArweaveTransactionParser
{
    /// <summary>Maximum accepted transaction JSON size.</summary>
    public const int MaxJsonBytes = 256 * 1024;

    /// <summary>Maximum number of tags.</summary>
    public const int MaxTags = 128;

    /// <summary>Maximum total bytes of tag names and values (the network limit is 2048 bytes).</summary>
    public const int MaxTagBytes = 4096;

    private const int MaxDecimalDigits = 40;

    /// <summary>Parses <paramref name="utf8Json"/>; returns <c>false</c> with a reason for any invalid input.</summary>
    public static bool TryParse(ReadOnlyMemory<byte> utf8Json, [NotNullWhen(true)] out ArweaveTransaction? transaction, out ContentFailureReason reason)
    {
        transaction = null;
        reason = ContentFailureReason.MalformedTransaction;
        if (utf8Json.Length > MaxJsonBytes)
        {
            reason = ContentFailureReason.TooLarge;
            return false;
        }

        try
        {
            using var doc = StrictJson.Parse(utf8Json, MaxJsonBytes);
            var root = doc.RootElement;
            if (!root.TryGetProperty("format", out var formatElement) || formatElement.ValueKind != JsonValueKind.Number
                || !formatElement.TryGetInt32(out var format))
            {
                return false;
            }

            if (format != 2)
            {
                reason = ContentFailureReason.UnsupportedFormat;
                return false;
            }

            if (!TryBytes(root, "id", out var idBytes, 32, 32)
                || !TryBytes(root, "last_tx", out var lastTx, 0, 48)
                || lastTx.Length is not (0 or 32 or 48)
                || !TryBytes(root, "owner", out var owner, RsaPssVerifier.MinModulusBytes, RsaPssVerifier.MaxModulusBytes)
                || owner[0] == 0
                || !TryBytes(root, "target", out var target, 0, 32)
                || target.Length is not (0 or 32)
                || !TryDecimal(root, "quantity", out var quantity, out _)
                || !TryDecimal(root, "reward", out var reward, out _)
                || !TryBytes(root, "data_root", out var dataRoot, 0, 32)
                || dataRoot.Length is not (0 or 32)
                || !TryDecimal(root, "data_size", out _, out var dataSize)
                || dataSize < 0
                || !TryBytes(root, "signature", out var signature, owner.Length, owner.Length)
                || !TryTags(root, out var tags))
            {
                return false;
            }

            if ((dataSize == 0) != (dataRoot.Length == 0))
            {
                return false;
            }

            transaction = new ArweaveTransaction(
                format, Base64Url.Encode(idBytes), lastTx, owner, tags, target, quantity, reward, dataRoot, dataSize, signature, utf8Json.ToArray());
            reason = ContentFailureReason.None;
            return true;
        }
        catch (FormatValidationException)
        {
            return false;
        }
    }

    private static bool TryBytes(JsonElement root, string name, [NotNullWhen(true)] out byte[]? bytes, int min, int max)
    {
        bytes = null;
        if (!root.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return Base64Url.TryDecode(e.GetString(), out bytes) && bytes.Length >= min && bytes.Length <= max;
    }

    private static bool TryDecimal(JsonElement root, string name, [NotNullWhen(true)] out string? text, out long value)
    {
        text = null;
        value = -1;
        if (!root.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var s = e.GetString()!;
        if (s.Length == 0 || s.Length > MaxDecimalDigits || !s.All(char.IsAsciiDigit) || (s.Length > 1 && s[0] == '0'))
        {
            return false;
        }

        text = s;
        if (!long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value))
        {
            value = -1;
        }

        return true;
    }

    private static bool TryTags(JsonElement root, [NotNullWhen(true)] out List<ArweaveTag>? tags)
    {
        tags = null;
        if (!root.TryGetProperty("tags", out var array) || array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > MaxTags)
        {
            return false;
        }

        var list = new List<ArweaveTag>();
        var total = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !TryBytes(item, "name", out var name, 0, MaxTagBytes)
                || !TryBytes(item, "value", out var value, 0, MaxTagBytes))
            {
                return false;
            }

            total += name.Length + value.Length;
            if (total > MaxTagBytes)
            {
                return false;
            }

            list.Add(new ArweaveTag(name, value));
        }

        tags = list;
        return true;
    }
}

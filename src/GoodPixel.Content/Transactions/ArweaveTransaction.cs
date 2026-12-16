using System.Security.Cryptography;
using System.Text;
using GoodPixel.Content.Crypto;

namespace GoodPixel.Content.Transactions;

/// <summary>A native Arweave transaction tag; name and value are raw bytes (base64url-decoded from the transaction JSON).</summary>
public sealed class ArweaveTag
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Creates a tag from raw bytes.</summary>
    public ArweaveTag(ReadOnlyMemory<byte> name, ReadOnlyMemory<byte> value)
    {
        Name = name;
        Value = value;
    }

    /// <summary>Creates a tag from UTF-8 text.</summary>
    public ArweaveTag(string name, string value)
        : this(StrictUtf8.GetBytes(name), StrictUtf8.GetBytes(value))
    {
    }

    /// <summary>Raw tag name bytes.</summary>
    public ReadOnlyMemory<byte> Name { get; }

    /// <summary>Raw tag value bytes.</summary>
    public ReadOnlyMemory<byte> Value { get; }

    /// <summary>Name decoded as strict UTF-8, or <c>null</c> if invalid.</summary>
    public string? NameText => TryDecode(Name.Span);

    /// <summary>Value decoded as strict UTF-8, or <c>null</c> if invalid.</summary>
    public string? ValueText => TryDecode(Value.Span);

    private static string? TryDecode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}

/// <summary>
/// A parsed native Arweave transaction envelope (format 2 fields). Instances are untrusted until
/// <see cref="ArweaveTransactionVerifier.Verify(ArweaveTransaction, IReadOnlyCollection{string})"/> succeeds.
/// </summary>
public sealed class ArweaveTransaction
{
    /// <summary>Creates a transaction from decoded fields.</summary>
    public ArweaveTransaction(
        int format,
        string id,
        ReadOnlyMemory<byte> lastTx,
        ReadOnlyMemory<byte> owner,
        IReadOnlyList<ArweaveTag> tags,
        ReadOnlyMemory<byte> target,
        string quantity,
        string reward,
        ReadOnlyMemory<byte> dataRoot,
        long dataSize,
        ReadOnlyMemory<byte> signature,
        ReadOnlyMemory<byte> rawJson = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(reward);
        Format = format;
        Id = id;
        LastTx = lastTx;
        Owner = owner;
        Tags = tags;
        Target = target;
        Quantity = quantity;
        Reward = reward;
        DataRoot = dataRoot;
        DataSize = dataSize;
        Signature = signature;
        RawJson = rawJson;
    }

    /// <summary>Transaction format (only 2 is accepted).</summary>
    public int Format { get; }

    /// <summary>Claimed transaction ID (base64url); verified as SHA-256 of <see cref="Signature"/>.</summary>
    public string Id { get; }

    /// <summary>Anchor (<c>last_tx</c>) bytes.</summary>
    public ReadOnlyMemory<byte> LastTx { get; }

    /// <summary>RSA public modulus bytes (big-endian).</summary>
    public ReadOnlyMemory<byte> Owner { get; }

    /// <summary>Signed tags in order.</summary>
    public IReadOnlyList<ArweaveTag> Tags { get; }

    /// <summary>Transfer target bytes (empty for data transactions).</summary>
    public ReadOnlyMemory<byte> Target { get; }

    /// <summary>Winston quantity as a canonical decimal string.</summary>
    public string Quantity { get; }

    /// <summary>Winston reward as a canonical decimal string.</summary>
    public string Reward { get; }

    /// <summary>Signed Merkle data root (empty for no data).</summary>
    public ReadOnlyMemory<byte> DataRoot { get; }

    /// <summary>Signed data size in bytes.</summary>
    public long DataSize { get; }

    /// <summary>RSA-PSS signature bytes.</summary>
    public ReadOnlyMemory<byte> Signature { get; }

    /// <summary>The exact gateway JSON this transaction was parsed from (kept as provenance material), if any.</summary>
    public ReadOnlyMemory<byte> RawJson { get; }

    /// <summary>Address derived from the owner key: base64url(SHA-256(modulus)).</summary>
    public string OwnerAddress => DeriveAddress(Owner.Span);

    /// <summary>Derives an Arweave RSA wallet address from its public modulus.</summary>
    public static string DeriveAddress(ReadOnlySpan<byte> ownerModulus) => Base64Url.Encode(SHA256.HashData(ownerModulus));

    /// <summary>Returns the value text of the single tag named <paramref name="name"/>; <c>null</c> if absent, duplicated or not UTF-8.</summary>
    public string? GetSingleTag(string name)
    {
        string? found = null;
        var count = 0;
        foreach (var tag in Tags)
        {
            if (string.Equals(tag.NameText, name, StringComparison.Ordinal))
            {
                count++;
                found = tag.ValueText;
            }
        }

        return count == 1 ? found : null;
    }

    /// <summary>Number of tags with the given name.</summary>
    public int CountTag(string name) => Tags.Count(t => string.Equals(t.NameText, name, StringComparison.Ordinal));

    /// <summary>
    /// Format-2 signature data, exactly arweave-js <c>getSignatureData</c>: deepHash(["2", owner, target, quantity, reward,
    /// last_tx, [[name, value], ...], data_size, data_root]).
    /// </summary>
    public byte[] GetSignatureData()
    {
        var tagNodes = new DeepHashNode[Tags.Count];
        for (var i = 0; i < Tags.Count; i++)
        {
            tagNodes[i] = DeepHashNode.List(DeepHashNode.Blob(Tags[i].Name), DeepHashNode.Blob(Tags[i].Value));
        }

        return ArweaveDeepHash.Hash(DeepHashNode.List(
            DeepHashNode.Utf8(Format.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            DeepHashNode.Blob(Owner),
            DeepHashNode.Blob(Target),
            DeepHashNode.Utf8(Quantity),
            DeepHashNode.Utf8(Reward),
            DeepHashNode.Blob(LastTx),
            DeepHashNode.List(tagNodes),
            DeepHashNode.Utf8(DataSize.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            DeepHashNode.Blob(DataRoot)));
    }
}

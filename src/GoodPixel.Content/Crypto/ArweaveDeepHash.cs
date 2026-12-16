using System.Globalization;
using System.Security.Cryptography;

namespace GoodPixel.Content.Crypto;

/// <summary>A node of an Arweave deep-hash input: either a byte blob or a list of nodes.</summary>
public sealed class DeepHashNode
{
    private DeepHashNode(ReadOnlyMemory<byte> blob, IReadOnlyList<DeepHashNode>? items)
    {
        BlobValue = blob;
        Items = items;
    }

    /// <summary>The blob bytes (only meaningful when <see cref="IsList"/> is false).</summary>
    public ReadOnlyMemory<byte> BlobValue { get; }

    /// <summary>The child nodes when this node is a list; otherwise <c>null</c>.</summary>
    public IReadOnlyList<DeepHashNode>? Items { get; }

    /// <summary>True when this node is a list.</summary>
    public bool IsList => Items is not null;

    /// <summary>Creates a blob node.</summary>
    public static DeepHashNode Blob(ReadOnlyMemory<byte> data) => new(data, null);

    /// <summary>Creates a blob node from the UTF-8 bytes of <paramref name="text"/>.</summary>
    public static DeepHashNode Utf8(string text) => new(System.Text.Encoding.UTF8.GetBytes(text), null);

    /// <summary>Creates a list node.</summary>
    public static DeepHashNode List(params DeepHashNode[] items) => new(default, items);

    /// <summary>Creates a list node.</summary>
    public static DeepHashNode List(IReadOnlyList<DeepHashNode> items) => new(default, items);
}

/// <summary>
/// Arweave deep hash (SHA-384) exactly as arweave-js <c>src/common/lib/deepHash.ts</c>:
/// blob = H(H("blob" + byteLength) || H(data)); list: acc = H("list" + count), then acc = H(acc || deepHash(item)) per item.
/// </summary>
public static class ArweaveDeepHash
{
    /// <summary>Size of the SHA-384 output in bytes.</summary>
    public const int HashSize = 48;

    /// <summary>Computes the deep hash of <paramref name="node"/>.</summary>
    public static byte[] Hash(DeepHashNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Span<byte> pair = stackalloc byte[HashSize * 2];
        if (node.Items is { } items)
        {
            var acc = SHA384.HashData(System.Text.Encoding.ASCII.GetBytes("list" + items.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (var item in items)
            {
                acc.CopyTo(pair);
                Hash(item).CopyTo(pair[HashSize..]);
                acc = SHA384.HashData(pair);
            }

            return acc;
        }

        var tag = System.Text.Encoding.ASCII.GetBytes("blob" + node.BlobValue.Length.ToString(CultureInfo.InvariantCulture));
        SHA384.HashData(tag, pair);
        SHA384.HashData(node.BlobValue.Span, pair[HashSize..]);
        return SHA384.HashData(pair);
    }
}

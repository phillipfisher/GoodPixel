using System.Security.Cryptography;

namespace GoodPixel.Content.Crypto;

/// <summary>
/// Arweave transaction data root (Merkle root of chunked data) exactly as arweave-js <c>src/common/lib/merkle.ts</c>
/// and the node's <c>ar_merkle</c>. This is not SHA-256 of the file.
/// </summary>
public static class ArweaveMerkle
{
    /// <summary>Maximum chunk size (256 KiB).</summary>
    public const int MaxChunkSize = 256 * 1024;

    /// <summary>Minimum size of the final chunk before the last two chunks are rebalanced (32 KiB).</summary>
    public const int MinChunkSize = 32 * 1024;

    /// <summary>Size of the big-endian offset notes hashed into the tree.</summary>
    public const int NoteSize = 32;

    private const int HashSize = 32;

    /// <summary>
    /// Computes the chunk byte ranges [start, end) produced by arweave-js <c>chunkData</c> for data of <paramref name="length"/> bytes.
    /// Data whose length is a multiple of <see cref="MaxChunkSize"/> yields a trailing zero-length chunk, as in arweave-js.
    /// </summary>
    public static IReadOnlyList<(long Start, long End)> ChunkRanges(long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        var ranges = new List<(long, long)>();
        long cursor = 0;
        var rest = length;
        while (rest >= MaxChunkSize)
        {
            long size = MaxChunkSize;
            var next = rest - MaxChunkSize;
            if (next > 0 && next < MinChunkSize)
            {
                size = (rest + 1) / 2;
            }

            ranges.Add((cursor, cursor + size));
            cursor += size;
            rest -= size;
        }

        ranges.Add((cursor, cursor + rest));
        return ranges;
    }

    /// <summary>
    /// Computes the transaction <c>data_root</c> for <paramref name="data"/>. Empty data has an empty data root
    /// (arweave-js <c>prepareChunks</c> sets <c>data_root = ""</c>), so an empty array is returned.
    /// </summary>
    public static byte[] ComputeDataRoot(ReadOnlySpan<byte> data) => data.IsEmpty ? [] : ComputeRootHash(data);

    /// <summary>Computes arweave-js <c>computeRootHash</c> (defined for empty input too: a single empty leaf).</summary>
    public static byte[] ComputeRootHash(ReadOnlySpan<byte> data)
    {
        var ranges = ChunkRanges(data.Length);
        var leaves = new List<Node>(ranges.Count);
        foreach (var (start, end) in ranges)
        {
            leaves.Add(Leaf(SHA256.HashData(data[(int)start..(int)end]), end));
        }

        return BuildRoot(leaves);
    }

    /// <summary>
    /// Computes the transaction <c>data_root</c> by streaming exactly <paramref name="length"/> bytes from <paramref name="stream"/>.
    /// Throws <see cref="EndOfStreamException"/> if the stream ends early.
    /// </summary>
    public static async Task<byte[]> ComputeDataRootAsync(Stream stream, long length, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (length == 0)
        {
            return [];
        }

        var ranges = ChunkRanges(length);
        var leaves = new List<Node>(ranges.Count);
        var buffer = new byte[MaxChunkSize];
        foreach (var (start, end) in ranges)
        {
            var size = (int)(end - start);
            await stream.ReadExactlyAsync(buffer.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
            leaves.Add(Leaf(SHA256.HashData(buffer.AsSpan(0, size)), end));
        }

        return BuildRoot(leaves);
    }

    private static Node Leaf(byte[] dataHash, long maxByteRange)
    {
        Span<byte> buf = stackalloc byte[HashSize * 2];
        SHA256.HashData(dataHash, buf);
        SHA256.HashData(Note(maxByteRange), buf[HashSize..]);
        return new Node(SHA256.HashData(buf), maxByteRange);
    }

    private static byte[] BuildRoot(List<Node> nodes)
    {
        Span<byte> buf = stackalloc byte[HashSize * 3];
        while (nodes.Count > 1)
        {
            var next = new List<Node>((nodes.Count + 1) / 2);
            for (var i = 0; i < nodes.Count; i += 2)
            {
                if (i + 1 >= nodes.Count)
                {
                    next.Add(nodes[i]);
                    continue;
                }

                var left = nodes[i];
                var right = nodes[i + 1];
                SHA256.HashData(left.Id, buf);
                SHA256.HashData(right.Id, buf.Slice(HashSize, HashSize));
                SHA256.HashData(Note(left.MaxByteRange), buf[(HashSize * 2)..]);
                next.Add(new Node(SHA256.HashData(buf), right.MaxByteRange));
            }

            nodes = next;
        }

        return nodes[0].Id;
    }

    /// <summary>arweave-js <c>intToBuffer</c>: 32-byte big-endian unsigned integer.</summary>
    internal static byte[] Note(long value)
    {
        var note = new byte[NoteSize];
        for (var i = NoteSize - 1; i >= 0 && value > 0; i--)
        {
            note[i] = (byte)(value & 0xFF);
            value >>= 8;
        }

        return note;
    }

    private readonly record struct Node(byte[] Id, long MaxByteRange);
}

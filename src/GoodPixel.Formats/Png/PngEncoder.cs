using System.Buffers.Binary;
using System.IO.Compression;

namespace GoodPixel.Formats.Png;

/// <summary>
/// Deterministic PNG encoder. Uses indexed colour (PLTE + tRNS) when the image has at most 256 distinct RGBA values,
/// otherwise RGB (if fully opaque) or RGBA. Output decodes back to exactly the input bytes.
/// </summary>
public static class PngEncoder
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static byte[] Encode(RgbaImage image, bool allowIndexed = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        var layout = Analyze(image, allowIndexed);
        var px = image.Pixels;
        var count = image.Width * image.Height;
        byte[] raw;
        if (layout.Entries is not null)
        {
            raw = new byte[count];
            for (var i = 0; i < count; i++)
            {
                raw[i] = (byte)layout.IndexOf![Pack(px, i * 4)];
            }
        }
        else if (layout.Bpp == 3)
        {
            raw = new byte[count * 3];
            for (var i = 0; i < count; i++)
            {
                raw[i * 3] = px[i * 4];
                raw[(i * 3) + 1] = px[(i * 4) + 1];
                raw[(i * 3) + 2] = px[(i * 4) + 2];
            }
        }
        else
        {
            raw = (byte[])px.Clone();
        }

        using var output = new MemoryStream();
        WriteHeader(output, image.Width, image.Height, layout);
        WriteChunk(output, "IDAT", Compress(Filter(raw, image.Width * layout.Bpp, image.Height, layout.Bpp, layout.ColorType == 3)));
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    /// <summary>
    /// Encodes <paramref name="image"/> enlarged by an integer nearest-neighbour <paramref name="scale"/> without
    /// materialising the enlarged pixels: each source row is expanded once and repeated with the Up filter (all
    /// zeros), so cost grows with the output's byte count only inside zlib. Decodes to exactly the enlarged image.
    /// </summary>
    public static byte[] EncodeScaled(RgbaImage image, int scale)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        var outWidth = checked(image.Width * scale);
        var outHeight = checked(image.Height * scale);
        var layout = Analyze(image, allowIndexed: true);
        var bpp = layout.Bpp;
        var rowBytes = checked(outWidth * bpp);
        var px = image.Pixels;

        var expanded = new byte[rowBytes];
        var line = new byte[rowBytes + 1];
        var repeat = new byte[rowBytes + 1];
        repeat[0] = 2; // Up: identical to the row above, so every data byte is zero.

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    var s = ((y * image.Width) + x) * 4;
                    var span = expanded.AsSpan(x * scale * bpp, scale * bpp);
                    if (layout.Entries is not null)
                    {
                        span.Fill((byte)layout.IndexOf![Pack(px, s)]);
                    }
                    else
                    {
                        for (var k = 0; k < span.Length; k += bpp)
                        {
                            px.AsSpan(s, bpp).CopyTo(span[k..]);
                        }
                    }
                }

                if (layout.Entries is not null)
                {
                    line[0] = 0;
                    expanded.CopyTo(line, 1);
                }
                else
                {
                    // Sub: runs of a repeated pixel become zeros.
                    line[0] = 1;
                    for (var i = 0; i < rowBytes; i++)
                    {
                        line[i + 1] = (byte)(expanded[i] - (i >= bpp ? expanded[i - bpp] : 0));
                    }
                }

                z.Write(line);
                for (var r = 1; r < scale; r++)
                {
                    z.Write(repeat);
                }
            }
        }

        using var output = new MemoryStream();
        WriteHeader(output, outWidth, outHeight, layout);
        WriteChunk(output, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private sealed record Layout(byte ColorType, int Bpp, List<uint>? Entries, Dictionary<uint, int>? IndexOf);

    /// <summary>Indexed when at most 256 distinct RGBA values, otherwise RGB (fully opaque) or RGBA.</summary>
    private static Layout Analyze(RgbaImage image, bool allowIndexed)
    {
        var px = image.Pixels;
        var count = image.Width * image.Height;
        if (allowIndexed)
        {
            Dictionary<uint, int> indexOf = [];
            List<uint> entries = [];
            for (var i = 0; i < count && entries.Count <= 256; i++)
            {
                var v = Pack(px, i * 4);
                if (!indexOf.ContainsKey(v))
                {
                    indexOf[v] = entries.Count;
                    entries.Add(v);
                }
            }

            if (entries.Count <= 256)
            {
                // Order: translucent entries first (keeps tRNS short), then stable first-seen order.
                entries = [.. entries.OrderBy(e => (e & 0xFF) == 255 ? 1 : 0).ThenBy(e => indexOf[e])];
                indexOf = entries.Select((e, i) => (e, i)).ToDictionary(t => t.e, t => t.i);
                return new Layout(3, 1, entries, indexOf);
            }
        }

        for (var i = 3; i < px.Length; i += 4)
        {
            if (px[i] != 255)
            {
                return new Layout(6, 4, null, null);
            }
        }

        return new Layout(2, 3, null, null);
    }

    private static void WriteHeader(Stream output, int width, int height, Layout layout)
    {
        output.Write(Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], height);
        ihdr[8] = 8;
        ihdr[9] = layout.ColorType;
        WriteChunk(output, "IHDR", ihdr);

        if (layout.Entries is { } entries)
        {
            var plte = new byte[entries.Count * 3];
            var alphaCount = entries.Count(e => (e & 0xFF) != 255);
            var trns = new byte[alphaCount];
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                plte[i * 3] = (byte)(e >> 24);
                plte[(i * 3) + 1] = (byte)(e >> 16);
                plte[(i * 3) + 2] = (byte)(e >> 8);
                if (i < alphaCount)
                {
                    trns[i] = (byte)e;
                }
            }

            WriteChunk(output, "PLTE", plte);
            if (alphaCount > 0)
            {
                WriteChunk(output, "tRNS", trns);
            }
        }
    }

    private static uint Pack(byte[] px, int i) =>
        ((uint)px[i] << 24) | ((uint)px[i + 1] << 16) | ((uint)px[i + 2] << 8) | px[i + 3];

    private static byte[] Filter(byte[] raw, int rowBytes, int height, int bpp, bool indexed)
    {
        var output = new byte[(rowBytes + 1) * height];
        var candidate = new byte[rowBytes];
        var best = new byte[rowBytes];
        for (var y = 0; y < height; y++)
        {
            var row = raw.AsSpan(y * rowBytes, rowBytes);
            var prev = y > 0 ? raw.AsSpan((y - 1) * rowBytes, rowBytes) : default;
            byte bestFilter = 0;
            row.CopyTo(best);
            if (!indexed)
            {
                var bestScore = Score(best);
                for (byte f = 1; f <= 4; f++)
                {
                    ApplyFilter(f, row, prev, candidate, bpp);
                    var score = Score(candidate);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestFilter = f;
                        candidate.CopyTo(best, 0);
                    }
                }
            }

            var o = y * (rowBytes + 1);
            output[o] = bestFilter;
            best.CopyTo(output, o + 1);
        }

        return output;
    }

    private static void ApplyFilter(byte f, ReadOnlySpan<byte> row, ReadOnlySpan<byte> prev, byte[] dst, int bpp)
    {
        for (var i = 0; i < row.Length; i++)
        {
            int a = i >= bpp ? row[i - bpp] : 0;
            int b = prev.IsEmpty ? 0 : prev[i];
            int c = i >= bpp && !prev.IsEmpty ? prev[i - bpp] : 0;
            dst[i] = f switch
            {
                1 => (byte)(row[i] - a),
                2 => (byte)(row[i] - b),
                3 => (byte)(row[i] - ((a + b) >> 1)),
                _ => (byte)(row[i] - PngDecoder.Paeth(a, b, c)),
            };
        }
    }

    private static long Score(ReadOnlySpan<byte> data)
    {
        long sum = 0;
        foreach (var b in data)
        {
            sum += b < 128 ? b : 256 - b;
        }

        return sum;
    }

    private static byte[] Compress(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            z.Write(data);
        }

        return ms.ToArray();
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> body)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, body.Length);
        System.Text.Encoding.ASCII.GetBytes(type, header[4..]);
        output.Write(header);
        output.Write(body);
        var crc = Crc32.Append(Crc32.Compute(header[4..]), body);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }
}

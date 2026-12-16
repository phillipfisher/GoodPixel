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
        using var output = new MemoryStream();
        output.Write(Signature);

        var px = image.Pixels;
        var count = image.Width * image.Height;
        Dictionary<uint, int>? indexOf = null;
        List<uint>? entries = null;
        if (allowIndexed)
        {
            indexOf = [];
            entries = [];
            for (var i = 0; i < count && entries.Count <= 256; i++)
            {
                var v = Pack(px, i * 4);
                if (!indexOf.ContainsKey(v))
                {
                    indexOf[v] = entries.Count;
                    entries.Add(v);
                }
            }

            if (entries.Count > 256)
            {
                indexOf = null;
                entries = null;
            }
        }

        byte colorType;
        int bpp;
        byte[] raw;
        if (entries is not null)
        {
            // Order: translucent entries first (keeps tRNS short), then stable first-seen order.
            entries = [.. entries.OrderBy(e => (e & 0xFF) == 255 ? 1 : 0).ThenBy(e => indexOf![e])];
            indexOf = entries.Select((e, i) => (e, i)).ToDictionary(t => t.e, t => t.i);
            colorType = 3;
            bpp = 1;
            raw = new byte[count];
            for (var i = 0; i < count; i++)
            {
                raw[i] = (byte)indexOf[Pack(px, i * 4)];
            }
        }
        else
        {
            var opaque = true;
            for (var i = 3; i < px.Length; i += 4)
            {
                if (px[i] != 255)
                {
                    opaque = false;
                    break;
                }
            }

            if (opaque)
            {
                colorType = 2;
                bpp = 3;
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
                colorType = 6;
                bpp = 4;
                raw = (byte[])px.Clone();
            }
        }

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], image.Height);
        ihdr[8] = 8;
        ihdr[9] = colorType;
        WriteChunk(output, "IHDR", ihdr);

        if (entries is not null)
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

        WriteChunk(output, "IDAT", Compress(Filter(raw, image.Width * bpp, image.Height, bpp, colorType == 3)));
        WriteChunk(output, "IEND", []);
        return output.ToArray();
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

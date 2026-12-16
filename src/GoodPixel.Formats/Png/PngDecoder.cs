using System.Buffers.Binary;
using System.IO.Compression;

namespace GoodPixel.Formats.Png;

/// <summary>
/// Strict, bounded PNG decoder producing exact 8-bit RGBA. Supports greyscale (1/2/4/8-bit), RGB8, indexed
/// (1/2/4/8-bit), grey+alpha 8, RGBA8, optional tRNS, Adam7 interlace. Ignores gAMA/iCCP/sRGB/cHRM: game comparison
/// uses raw channel values. Rejects animation, 16-bit, unknown critical chunks, bad CRCs and oversized images before
/// allocating pixel memory.
/// </summary>
public static class PngDecoder
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static RgbaImage Decode(ReadOnlySpan<byte> data, FormatLimits? limits = null)
    {
        limits ??= FormatLimits.Default;
        if (data.Length < Signature.Length || !data[..Signature.Length].SequenceEqual(Signature))
        {
            throw Malformed("Not a PNG file.");
        }

        var pos = Signature.Length;
        Header? header = null;
        byte[]? palette = null;
        byte[]? trns = null;
        using var idat = new MemoryStream();
        var sawIdat = false;
        var idatEnded = false;
        var sawEnd = false;

        while (pos < data.Length)
        {
            if (data.Length - pos < 12)
            {
                throw Malformed("Truncated chunk.");
            }

            var length = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            if (length > int.MaxValue || length > (uint)(data.Length - pos - 12))
            {
                throw Malformed("Chunk length exceeds file.");
            }

            var type = data.Slice(pos + 4, 4);
            var body = data.Slice(pos + 8, (int)length);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 8 + (int)length)..]);
            if (Crc32.Compute(data.Slice(pos + 4, 4 + (int)length)) != crc)
            {
                throw new FormatValidationException(FormatError.PngChecksum, "PNG chunk checksum mismatch.");
            }

            pos += 12 + (int)length;
            var name = System.Text.Encoding.ASCII.GetString(type);
            foreach (var c in type)
            {
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')))
                {
                    throw Malformed("Invalid chunk type.");
                }
            }

            if (header is null && name != "IHDR")
            {
                throw Malformed("IHDR must be first.");
            }

            if (sawIdat && name != "IDAT")
            {
                idatEnded = true;
            }

            switch (name)
            {
                case "IHDR":
                    if (header is not null)
                    {
                        throw Malformed("Duplicate IHDR.");
                    }

                    header = ParseHeader(body, limits);
                    break;
                case "PLTE":
                    if (palette is not null || sawIdat || body.Length == 0 || body.Length % 3 != 0 || body.Length / 3 > 256)
                    {
                        throw Malformed("Invalid PLTE.");
                    }

                    palette = body.ToArray();
                    break;
                case "tRNS":
                    if (trns is not null || sawIdat)
                    {
                        throw Malformed("Invalid tRNS.");
                    }

                    trns = body.ToArray();
                    break;
                case "IDAT":
                    if (idatEnded)
                    {
                        throw Malformed("Non-consecutive IDAT chunks.");
                    }

                    sawIdat = true;
                    idat.Write(body);
                    break;
                case "IEND":
                    sawEnd = true;
                    break;
                case "acTL":
                case "fcTL":
                case "fdAT":
                    throw new FormatValidationException(FormatError.PngAnimated, "Animated PNG is not supported.");
                default:
                    if (char.IsUpper(name[0]))
                    {
                        throw new FormatValidationException(FormatError.PngUnsupported, $"Unsupported critical chunk {name}.");
                    }

                    break;
            }

            if (sawEnd)
            {
                break;
            }
        }

        if (header is not { } h || !sawIdat || !sawEnd)
        {
            throw Malformed("Missing required PNG chunks.");
        }

        if (h.ColorType == 3 && palette is null)
        {
            throw Malformed("Indexed PNG without palette.");
        }

        ValidateTrns(h, palette, trns);

        var raw = Inflate(idat.ToArray(), h.RawSize);
        return Expand(h, raw, palette, trns);
    }

    private static Header ParseHeader(ReadOnlySpan<byte> body, FormatLimits limits)
    {
        if (body.Length != 13)
        {
            throw Malformed("Invalid IHDR length.");
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(body);
        var height = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
        var depth = body[8];
        var colorType = body[9];
        if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue)
        {
            throw Malformed("Invalid dimensions.");
        }

        if (width > limits.MaxDimension || height > limits.MaxDimension || (long)width * height > limits.MaxPixels
            || (long)width * height * 4 > limits.MaxDecodedBytes)
        {
            throw new FormatValidationException(FormatError.PngTooLarge, $"Image {width}×{height} exceeds this device's safety limits.");
        }

        if (body[10] != 0 || body[11] != 0 || body[12] > 1)
        {
            throw Malformed("Unsupported compression, filter or interlace method.");
        }

        var valid = colorType switch
        {
            0 => depth is 1 or 2 or 4 or 8 or 16,
            2 or 4 or 6 => depth is 8 or 16,
            3 => depth is 1 or 2 or 4 or 8,
            _ => false,
        };
        if (!valid)
        {
            throw Malformed("Invalid bit depth/colour type combination.");
        }

        if (depth == 16)
        {
            throw new FormatValidationException(FormatError.PngUnsupported, "16-bit PNG is not supported in format v1.");
        }

        return new Header((int)width, (int)height, depth, colorType, body[12] == 1);
    }

    private static void ValidateTrns(Header h, byte[]? palette, byte[]? trns)
    {
        if (trns is null)
        {
            return;
        }

        var ok = h.ColorType switch
        {
            0 => trns.Length == 2,
            2 => trns.Length == 6,
            3 => trns.Length <= palette!.Length / 3,
            _ => false,
        };
        if (!ok)
        {
            throw Malformed("Invalid tRNS for colour type.");
        }
    }

    private static byte[] Inflate(byte[] compressed, long expected)
    {
        if (expected > int.MaxValue)
        {
            throw new FormatValidationException(FormatError.PngTooLarge, "Image data too large.");
        }

        var output = new byte[expected];
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            var read = 0;
            while (read < output.Length)
            {
                var n = z.Read(output, read, output.Length - read);
                if (n == 0)
                {
                    throw Malformed("Image data is truncated.");
                }

                read += n;
            }

            Span<byte> extra = stackalloc byte[1];
            if (z.Read(extra) != 0)
            {
                throw Malformed("Image data has unexpected trailing bytes.");
            }
        }
        catch (InvalidDataException ex)
        {
            throw Malformed("Image data is corrupt.", ex);
        }

        return output;
    }

    private static RgbaImage Expand(Header h, byte[] raw, byte[]? palette, byte[]? trns)
    {
        var image = RgbaImage.Create(h.Width, h.Height);
        var offset = 0;
        foreach (var pass in Passes(h))
        {
            if (pass.Width == 0 || pass.Height == 0)
            {
                continue;
            }

            var rowBytes = h.RowBytes(pass.Width);
            var bpp = Math.Max(1, h.BitsPerPixel / 8);
            var prev = new byte[rowBytes];
            var cur = new byte[rowBytes];
            for (var y = 0; y < pass.Height; y++)
            {
                var filter = raw[offset];
                Array.Copy(raw, offset + 1, cur, 0, rowBytes);
                offset += rowBytes + 1;
                Unfilter(filter, cur, prev, bpp);
                for (var x = 0; x < pass.Width; x++)
                {
                    WritePixel(h, cur, x, image, pass.X0 + (x * pass.Dx), pass.Y0 + (y * pass.Dy), palette, trns);
                }

                (prev, cur) = (cur, prev);
            }
        }

        return image;
    }

    private static void Unfilter(byte filter, byte[] cur, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0:
                break;
            case 1:
                for (var i = bpp; i < cur.Length; i++)
                {
                    cur[i] += cur[i - bpp];
                }

                break;
            case 2:
                for (var i = 0; i < cur.Length; i++)
                {
                    cur[i] += prev[i];
                }

                break;
            case 3:
                for (var i = 0; i < cur.Length; i++)
                {
                    var left = i >= bpp ? cur[i - bpp] : 0;
                    cur[i] += (byte)((left + prev[i]) >> 1);
                }

                break;
            case 4:
                for (var i = 0; i < cur.Length; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0;
                    int b = prev[i];
                    int c = i >= bpp ? prev[i - bpp] : 0;
                    cur[i] += (byte)Paeth(a, b, c);
                }

                break;
            default:
                throw Malformed("Unknown row filter.");
        }
    }

    internal static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void WritePixel(Header h, byte[] row, int x, RgbaImage image, int ix, int iy, byte[]? palette, byte[]? trns)
    {
        byte r, g, b, a = 255;
        switch (h.ColorType)
        {
            case 0:
            {
                var v = Sample(row, x, h.BitDepth);
                var max = (1 << h.BitDepth) - 1;
                var gray = (byte)(v * 255 / max);
                r = g = b = gray;
                if (trns is not null && BinaryPrimitives.ReadUInt16BigEndian(trns) == v)
                {
                    a = 0;
                }

                break;
            }

            case 2:
                r = row[x * 3];
                g = row[(x * 3) + 1];
                b = row[(x * 3) + 2];
                if (trns is not null && BinaryPrimitives.ReadUInt16BigEndian(trns) == r
                    && BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(2)) == g
                    && BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(4)) == b)
                {
                    a = 0;
                }

                break;
            case 3:
            {
                var idx = Sample(row, x, h.BitDepth);
                if (idx * 3 >= palette!.Length)
                {
                    throw Malformed("Palette index out of range.");
                }

                r = palette[idx * 3];
                g = palette[(idx * 3) + 1];
                b = palette[(idx * 3) + 2];
                if (trns is not null && idx < trns.Length)
                {
                    a = trns[idx];
                }

                break;
            }

            case 4:
                r = g = b = row[x * 2];
                a = row[(x * 2) + 1];
                break;
            default:
                r = row[x * 4];
                g = row[(x * 4) + 1];
                b = row[(x * 4) + 2];
                a = row[(x * 4) + 3];
                break;
        }

        image.SetPixel(ix, iy, r, g, b, a);
    }

    private static int Sample(byte[] row, int x, int depth)
    {
        if (depth == 8)
        {
            return row[x];
        }

        var bitIndex = x * depth;
        var shift = 8 - depth - (bitIndex % 8);
        return (row[bitIndex / 8] >> shift) & ((1 << depth) - 1);
    }

    private static IEnumerable<Pass> Passes(Header h)
    {
        if (!h.Interlaced)
        {
            yield return new Pass(0, 0, 1, 1, h.Width, h.Height);
            yield break;
        }

        int[] x0 = [0, 4, 0, 2, 0, 1, 0];
        int[] y0 = [0, 0, 4, 0, 2, 0, 1];
        int[] dx = [8, 8, 4, 4, 2, 2, 1];
        int[] dy = [8, 8, 8, 4, 4, 2, 2];
        for (var i = 0; i < 7; i++)
        {
            var w = (h.Width - x0[i] + dx[i] - 1) / dx[i];
            var hh = (h.Height - y0[i] + dy[i] - 1) / dy[i];
            yield return new Pass(x0[i], y0[i], dx[i], dy[i], Math.Max(0, w), Math.Max(0, hh));
        }
    }

    private static FormatValidationException Malformed(string message, Exception? inner = null) =>
        new(FormatError.PngMalformed, message, inner);

    private readonly record struct Pass(int X0, int Y0, int Dx, int Dy, int Width, int Height);

    private readonly record struct Header(int Width, int Height, int BitDepth, int ColorType, bool Interlaced)
    {
        public int Channels => ColorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };

        public int BitsPerPixel => Channels * BitDepth;

        public int RowBytes(int width) => (int)(((long)width * BitsPerPixel + 7) / 8);

        public long RawSize
        {
            get
            {
                long total = 0;
                foreach (var p in Passes(this))
                {
                    if (p.Width > 0 && p.Height > 0)
                    {
                        total += (long)p.Height * (RowBytes(p.Width) + 1);
                    }
                }

                return total;
            }
        }
    }
}

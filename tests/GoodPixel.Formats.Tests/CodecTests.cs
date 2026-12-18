using System.Buffers.Binary;
using System.IO.Compression;
using GoodPixel.Core;
using GoodPixel.Core.Geometry;
using GoodPixel.Formats.Backup;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Formats.Progress;

namespace GoodPixel.Formats.Tests;

public class PngTests
{
    private static RgbaImage Random(int w, int h, int colors, bool translucent, int seed)
    {
        var rng = new Random(seed);
        var palette = Enumerable.Range(0, colors).Select(_ => new byte[] { (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), translucent ? (byte)rng.Next(256) : (byte)255 }).ToArray();
        var img = RgbaImage.Create(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var c = palette[rng.Next(colors)];
                img.SetPixel(x, y, c[0], c[1], c[2], c[3]);
            }
        }

        return img;
    }

    [Theory]
    [InlineData(1, 1, 1, false)]
    [InlineData(17, 5, 2, false)]
    [InlineData(64, 64, 16, true)]
    [InlineData(33, 7, 256, true)]
    [InlineData(40, 40, 1000, false)]
    [InlineData(40, 40, 1000, true)]
    public void Encode_decode_roundtrip_is_exact(int w, int h, int colors, bool translucent)
    {
        var img = Random(w, h, colors, translucent, w * 31 + colors);
        var back = PngDecoder.Decode(PngEncoder.Encode(img));
        Assert.Equal(w, back.Width);
        Assert.Equal(h, back.Height);
        Assert.Equal(img.Pixels, back.Pixels);
        var rgbaOnly = PngDecoder.Decode(PngEncoder.Encode(img, allowIndexed: false));
        Assert.Equal(img.Pixels, rgbaOnly.Pixels);
    }

    [Theory]
    [InlineData(3, 2, 5, true, 7)]
    [InlineData(20, 20, 1000, false, 3)]
    [InlineData(20, 20, 1000, true, 4)]
    [InlineData(5, 4, 2, false, 1)]
    public void EncodeScaled_decodes_to_exact_nearest_enlargement(int w, int h, int colors, bool translucent, int scale)
    {
        var img = Random(w, h, colors, translucent, w * 7 + colors);
        var back = PngDecoder.Decode(PngEncoder.EncodeScaled(img, scale));
        Assert.Equal(w * scale, back.Width);
        Assert.Equal(h * scale, back.Height);
        for (var y = 0; y < back.Height; y++)
        {
            for (var x = 0; x < back.Width; x++)
            {
                Assert.Equal(img.GetPixel(x / scale, y / scale), back.GetPixel(x, y));
            }
        }
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        var buf = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(buf, 4);
        data.CopyTo(buf, 8);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8 + data.Length), Crc32.Compute(buf.AsSpan(4, 4 + data.Length)));
        return buf;
    }

    private static byte[] ZlibOf(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal))
        {
            z.Write(raw);
        }

        return ms.ToArray();
    }

    private static byte[] Png(int w, int h, byte depth, byte type, byte interlace, byte[] raw, params byte[][] extra)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = depth;
        ihdr[9] = type;
        ihdr[12] = interlace;
        var parts = new List<byte[]> { new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, Chunk("IHDR", ihdr) };
        parts.AddRange(extra);
        parts.Add(Chunk("IDAT", ZlibOf(raw)));
        parts.Add(Chunk("IEND", []));
        return parts.SelectMany(p => p).ToArray();
    }

    [Fact]
    public void Decodes_grayscale_1bit_and_palette_with_trns()
    {
        // 3x1 gray 1-bit: pixels 1,0,1 => bits 101xxxxx
        var gray = PngDecoder.Decode(Png(3, 1, 1, 0, 0, [0, 0b1010_0000]));
        Assert.Equal(0xFFFFFFFFu, gray.GetPixel(0, 0));
        Assert.Equal(0x000000FFu, gray.GetPixel(1, 0));
        var plte = Chunk("PLTE", [10, 20, 30, 40, 50, 60]);
        var trns = Chunk("tRNS", [0]);
        var pal = PngDecoder.Decode(Png(2, 1, 8, 3, 0, [0, 0, 1], plte, trns));
        Assert.Equal(0x0A141E00u, pal.GetPixel(0, 0));
        Assert.Equal(0x28323CFFu, pal.GetPixel(1, 0));
    }

    [Fact]
    public void Decodes_adam7_interlaced_rgb()
    {
        // 1x1 interlaced: only pass 1 has data.
        var img = PngDecoder.Decode(Png(1, 1, 8, 2, 1, [0, 1, 2, 3]));
        Assert.Equal(0x010203FFu, img.GetPixel(0, 0));

        // 3x3 interlaced RGB; compare to the same image non-interlaced.
        var px = Enumerable.Range(0, 9).Select(i => new byte[] { (byte)(i * 10), (byte)(i * 20), (byte)i }).ToArray();
        byte[] Row(params int[] idx) => [0, .. idx.SelectMany(i => px[i])];
        var nonInterlaced = PngDecoder.Decode(Png(3, 3, 8, 2, 0, [.. Row(0, 1, 2), .. Row(3, 4, 5), .. Row(6, 7, 8)]));
        // Adam7 passes for 3x3: p1 (0,0); p2 none; p3 none... p4 (2,0); p5 (0,2),(2,2); p6 (1,0),(1,2); p7 rows 1: (0,1),(1,1),(2,1)
        byte[] raw = [.. Row(0), .. Row(2), .. Row(6, 8), .. Row(1), .. Row(7), .. Row(3, 4, 5)];
        var interlaced = PngDecoder.Decode(Png(3, 3, 8, 2, 1, raw));
        Assert.Equal(nonInterlaced.Pixels, interlaced.Pixels);
    }

    [Fact]
    public void Rejects_malformed_pngs()
    {
        var good = PngEncoder.Encode(Random(4, 4, 3, false, 1));
        Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(good.AsSpan(0, good.Length - 20)));
        var badCrc = (byte[])good.Clone();
        badCrc[20] ^= 1;
        Assert.Equal(FormatError.PngChecksum, Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(badCrc)).Error);
        Assert.Throws<FormatValidationException>(() => PngDecoder.Decode([1, 2, 3, 4, 5, 6, 7, 8, 9]));
        Assert.Equal(FormatError.PngUnsupported, Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(Png(1, 1, 16, 2, 0, new byte[7]))).Error);
        var actl = Chunk("acTL", new byte[8]);
        Assert.Equal(FormatError.PngAnimated, Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(Png(1, 1, 8, 2, 0, [0, 1, 2, 3], actl))).Error);
        var unknownCritical = Chunk("ABCD", [1]);
        Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(Png(1, 1, 8, 2, 0, [0, 1, 2, 3], unknownCritical)));
        Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(Png(2, 1, 8, 2, 0, [0, 1, 2, 3])));
        Assert.Equal(FormatError.PngTooLarge, Assert.Throws<FormatValidationException>(() => PngDecoder.Decode(Png(100000, 1, 8, 2, 0, [0]))).Error);
    }
}

public class ProgressAndBackupTests
{
    private static PuzzlePackage Pkg(string name) => PuzzlePackageReader.Read(PackageTests.Fixture(name));

    [Fact]
    public void Progress_state_roundtrip_and_clamping()
    {
        var s = new ProgressState
        {
            PuzzleId = Guid.Parse("a4dce833-501e-4349-afc9-278ad32200d0"),
            PuzzleHash = new string('a', 64),
            SelectedColor = 3,
            Zoom = 2.5,
            CanvasPosition = new Vec2(0.25, 0.75),
            LastPlayed = new DateTimeOffset(2026, 12, 15, 2, 30, 0, TimeSpan.Zero),
        };
        var back = ProgressCodec.ReadState(ProgressCodec.WriteState(s), 8);
        Assert.Equal(s, back);
        var wild = """{"formatVersion":"1.0","puzzleId":"a4dce833-501e-4349-afc9-278ad32200d0","puzzleHash":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","selectedColor":99,"zoom":0.1,"canvasPosition":{"x":-4,"y":7},"lastPlayed":"2026-12-15T02:30:00Z"}"""u8.ToArray();
        var c = ProgressCodec.ReadState(wild, 8);
        Assert.Equal(8, c.SelectedColor);
        Assert.Equal(1.0, c.Zoom);
        Assert.Equal(new Vec2(0, 1), c.CanvasPosition);
        Assert.Equal(new string('a', 64), c.PuzzleHash);
    }

    [Fact]
    public void Colored_roundtrip_preserves_correct_and_wrong()
    {
        var image = Pkg("easy").Image;
        var board = new PaintBoard(image);
        var rng = new Random(5);
        for (var i = 0; i < 500; i++)
        {
            board.Paint(rng.Next(image.Width), rng.Next(image.Height), rng.Next(image.Palette.Count), smartFill: false);
        }

        var painted = ProgressCodec.ReadColored(image, ProgressCodec.WriteColored(image, board.Painted));
        Assert.Equal(board.Painted.ToArray(), painted);
        var restored = PaintBoard.FromPainted(image, painted);
        Assert.Equal(board.CorrectCount, restored.CorrectCount);
        Assert.Equal(board.WrongCount, restored.WrongCount);
    }

    [Fact]
    public void Colored_rejects_size_mismatch_and_foreign_colors()
    {
        var image = Pkg("beginner").Image;
        var other = Pkg("easy").Image;
        Assert.Equal(FormatError.ProgressMismatch, Assert.Throws<FormatValidationException>(() =>
            ProgressCodec.ReadColored(image, ProgressCodec.WriteColored(other, new int[other.Target.Length].Select(_ => -1).ToArray()))).Error);
        var foreign = RgbaImage.Create(16, 16);
        foreign.SetPixel(0, 0, 1, 2, 3, 255);
        var err = Assert.Throws<FormatValidationException>(() => ProgressCodec.ReadColored(image, PngEncoder.Encode(foreign))).Error;
        Assert.True(err is FormatError.PngColorNotInPalette or FormatError.ProgressMismatch);
    }

    private static byte[] MakeBackup(Action<BackupWriter>? extra = null)
    {
        var p = Pkg("medium");
        using var ms = new MemoryStream();
        using (var w = new BackupWriter(ms))
        {
            w.Add(BackupPaths.Package(p.PuzzleId), p.Bytes.Span);
            w.Add(BackupPaths.ProgressState(p.PuzzleId), "{}"u8);
            w.Add(BackupPaths.ProgressColored(p.PuzzleId), [1, 2, 3]);
            w.Add(BackupPaths.Settings, "{}"u8);
            extra?.Invoke(w);
            w.Complete(new BackupManifest
            {
                AppVersion = "1.0.0",
                CreatedAt = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero),
                Puzzles = [new BackupPuzzle { PuzzleId = p.PuzzleId, PackageHash = p.Sha256, Source = BackupSource.Personal, HasPackage = true, HasProgress = true }],
            });
        }

        return ms.ToArray();
    }

    [Fact]
    public void Backup_roundtrip_verifies_entries()
    {
        var bytes = MakeBackup();
        Assert.Equal(bytes, MakeBackup());
        var r = BackupReader.Open(new MemoryStream(bytes));
        Assert.True(r.Manifest.HasSettings);
        var p = Assert.Single(r.Manifest.Puzzles);
        Assert.Equal(Pkg("medium").Bytes.ToArray(), r.Read(BackupPaths.Package(p.PuzzleId)));
        Assert.Equal([1, 2, 3], r.Read(BackupPaths.ProgressColored(p.PuzzleId)));
        Assert.Equal(4, r.Manifest.Files.Count);
    }

    [Fact]
    public void Backup_rejects_bad_paths_and_tampering()
    {
        using (var w = new BackupWriter(new MemoryStream()))
        {
            Assert.Throws<ArgumentException>(() => w.Add("../evil", [1]));
            Assert.Throws<ArgumentException>(() => w.Add("puzzles/NOTUUID.goodpixel", [1]));
        }

        var bytes = MakeBackup();
        Assert.Throws<FormatValidationException>(() => BackupReader.Open(new MemoryStream(bytes[..(bytes.Length - 30)])));
        Assert.Throws<FormatValidationException>(() => BackupReader.Open(new MemoryStream(PackageTests.Fixture("beginner"))));
    }

    [Fact]
    public void Backup_without_manifest_is_never_produced_on_failure()
    {
        var ms = new MemoryStream();
        using (var w = new BackupWriter(ms))
        {
            w.Add(BackupPaths.Settings, "{}"u8);
        }

        Assert.Throws<FormatValidationException>(() => BackupReader.Open(new MemoryStream(ms.ToArray())));
    }
}

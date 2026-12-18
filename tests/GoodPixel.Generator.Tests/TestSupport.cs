using System.Diagnostics;
using GoodPixel.Core;
using GoodPixel.Formats.Png;

namespace GoodPixel.Generator.Tests;

/// <summary>A unique temporary directory deleted (including read-only Git objects) on dispose.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "goodpixel-gen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string Dir(params string[] parts)
    {
        var d = File(parts);
        Directory.CreateDirectory(d);
        return d;
    }

    public void Dispose()
    {
        if (!Directory.Exists(Path))
        {
            return;
        }

        foreach (var f in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
        {
            System.IO.File.SetAttributes(f, FileAttributes.Normal);
        }

        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Procedural, deterministic test artwork.</summary>
internal static class Art
{
    public static readonly Guid FixedId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    public static readonly DateTimeOffset FixedDate = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    public static RgbaImage Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var img = RgbaImage.Create(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                img.SetPixel(x, y, r, g, b, a);
            }
        }

        return img;
    }

    /// <summary>Smooth two-axis gradient with far more than 256 colours (auto mode treats it as a photo).</summary>
    public static RgbaImage Gradient(int w, int h, bool reverse = false)
    {
        var img = RgbaImage.Create(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var xx = reverse ? w - 1 - x : x;
                img.SetPixel(x, y, (byte)(xx * 255 / Math.Max(1, w - 1)), (byte)(y * 255 / Math.Max(1, h - 1)), (byte)(((xx * 7) + (y * 13)) % 256), 255);
            }
        }

        return img;
    }

    /// <summary>Gradient plus deterministic per-pixel noise: many distinct colours, photo-like.</summary>
    public static RgbaImage Photo(int w, int h, int seed = 1)
    {
        var rng = new Random(seed);
        var img = Gradient(w, h);
        var px = img.Pixels;
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = (byte)Math.Clamp(px[i] + rng.Next(-20, 21), 0, 255);
            px[i + 1] = (byte)Math.Clamp(px[i + 1] + rng.Next(-20, 21), 0, 255);
            px[i + 2] = (byte)Math.Clamp(px[i + 2] + rng.Next(-20, 21), 0, 255);
        }

        return img;
    }

    public static readonly Rgb[] SpritePalette = [new(0xE5, 0x39, 0x35), new(0x1E, 0x88, 0xE5), new(0xFD, 0xD8, 0x35), new(0x43, 0xA0, 0x47)];

    /// <summary>An 8×8 four-colour sprite with a transparent corner; value = palette index or -1.</summary>
    public static int[] SpriteCells()
    {
        var cells = new int[64];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                cells[(y * 8) + x] = x == 0 && y == 0 ? -1 : ((x / 2) + y) % 4;
            }
        }

        return cells;
    }

    /// <summary>The sprite enlarged <paramref name="scale"/>× with nearest neighbour.</summary>
    public static RgbaImage Sprite(int scale)
    {
        var cells = SpriteCells();
        var img = RgbaImage.Create(8 * scale, 8 * scale);
        for (var y = 0; y < img.Height; y++)
        {
            for (var x = 0; x < img.Width; x++)
            {
                var c = cells[((y / scale) * 8) + (x / scale)];
                if (c >= 0)
                {
                    var p = SpritePalette[c];
                    img.SetPixel(x, y, p.R, p.G, p.B, 255);
                }
            }
        }

        return img;
    }

    public static string WritePng(string path, RgbaImage image)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, PngEncoder.Encode(image, allowIndexed: false));
        return path;
    }

    public static GenerateRequest Request(string source, string? outputDir, ImageOptions image, string name = "Test Puzzle", string category = "Animals", Guid? id = null) => new()
    {
        SourcePath = source,
        Name = name,
        Category = category,
        Tags = ["test"],
        Image = image,
        DatePublished = FixedDate,
        DateIsDateOnly = true,
        PuzzleId = id ?? FixedId,
        OutputDirectory = outputDir,
    };

    public static ImageOptions Custom(int w, int h, int colors, ProcessingMode mode = ProcessingMode.Auto, FitMode fit = FitMode.Crop) =>
        new() { Width = w, Height = h, Colors = colors, Mode = mode, Fit = fit };

    public static ImageOptions Preset(Difficulty d) => new() { Difficulty = d };

    public static string[] FilesIn(string dir) => Directory.Exists(dir)
        ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        : [];
}

internal static class Git
{
    public static string Run(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout.GetAwaiter().GetResult();
    }

    public static void Init(string dir)
    {
        Run(dir, "init", "-q", "-b", "main");
        Run(dir, "config", "user.name", "GoodPixel Tests");
        Run(dir, "config", "user.email", "tests@example.invalid");
        Run(dir, "config", "commit.gpgsign", "false");
        Run(dir, "config", "core.autocrlf", "false");
    }

    public static void CommitAll(string dir, string message)
    {
        Run(dir, "add", "-A");
        Run(dir, "commit", "-q", "-m", message);
    }
}

using System.Diagnostics;
using System.Text.Json;
using GoodPixel.Formats.Png;

namespace GoodPixel.Generator.Cli.Tests;

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "goodpixel-cli-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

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

internal sealed record CliRun(int ExitCode, string Stdout, string Stderr)
{
    /// <summary>Parses stdout as exactly one JSON document (throws if there is anything else).</summary>
    public JsonElement Envelope()
    {
        using var doc = JsonDocument.Parse(Stdout);
        var root = doc.RootElement.Clone();
        Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
        Assert.Equal(ExitCode == 0, root.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("warnings").ValueKind);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("errors").ValueKind);
        return root;
    }

    public IEnumerable<string> ErrorCodes() => Envelope().GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("code").GetString()!);
}

internal static class Cli
{
    public const string FixedId = "0f8fad5b-d9cb-469f-a165-70867728950e";

    public static async Task<CliRun> Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await GoodPixelCli.RunAsync(args, stdout, stderr, TestContext.Current.CancellationToken);
        return new CliRun(code, stdout.ToString(), stderr.ToString());
    }

    public static string WritePhoto(string path, int w = 32, int h = 32, int seed = 1)
    {
        var rng = new Random(seed);
        var img = RgbaImage.Create(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                img.SetPixel(x, y, (byte)Math.Clamp((x * 255 / w) + rng.Next(-20, 21), 0, 255), (byte)Math.Clamp((y * 255 / h) + rng.Next(-20, 21), 0, 255), (byte)rng.Next(0, 256), 255);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, PngEncoder.Encode(img, allowIndexed: false));
        return path;
    }

    public static string[] GenerateArgs(string source, string outputDir, string name = "Test Fox", string id = FixedId) =>
        ["generate", source, "--name", name, "--category", "Animals", "--difficulty", "beginner", "--id", id, "--date-published", "2026-12-01", "--output-dir", outputDir];

    public static void Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {err.GetAwaiter().GetResult()}");
        }
    }
}

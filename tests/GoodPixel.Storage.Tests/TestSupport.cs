using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Progress;
using GoodPixel.Storage.Library;

namespace GoodPixel.Storage.Tests;

internal sealed class FixtureBundle(params string[] names) : IBundledContent
{
    public IReadOnlyList<string> AssetNames { get; } = names;

    public Task<byte[]> ReadAsync(string assetName, CancellationToken ct = default) => Task.FromResult(Fixtures.Bytes(assetName));
}


internal static class Fixtures
{
    public static readonly Guid Beginner = Guid.Parse("a4dce833-501e-4349-afc9-278ad32200d0");
    public static readonly Guid Easy = Guid.Parse("745e7de4-4267-40e8-b5d0-12e2b092103e");
    public static readonly Guid Medium = Guid.Parse("92b995b1-04c1-4c75-a248-2eacd3be8b2a");

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name.EndsWith(".goodpixel", StringComparison.Ordinal) ? name : name + ".goodpixel"));

    public static PuzzlePackage Package(string name) => PuzzlePackageReader.Read(Bytes(name));

    /// <summary>Same puzzle ID, different bytes (renamed) to provoke hash conflicts.</summary>
    public static PuzzlePackage Variant(string name)
    {
        var p = Package(name);
        return PuzzlePackageReader.Read(PuzzlePackageWriter.Write(p.PuzzleId, p.Metadata with { Name = p.Metadata.Name + " variant" }, p.Image));
    }

    /// <summary>Paints the first <paramref name="count"/> playable cells correctly.</summary>
    public static int[] Painted(PuzzleImage image, int count)
    {
        var painted = new int[image.Target.Length];
        Array.Fill(painted, PaintBoard.Unpainted);
        for (var i = 0; i < painted.Length && count > 0; i++)
        {
            if (image.TargetAt(i) != PuzzleImage.Transparent)
            {
                painted[i] = image.TargetAt(i);
                count--;
            }
        }

        return painted;
    }

    public static ProgressState State(PuzzlePackage p, DateTimeOffset at) => new() { PuzzleId = p.PuzzleId, PuzzleHash = p.Sha256, LastPlayed = at };
}

internal sealed class TempRoot : IDisposable
{
    public TempRoot() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gp-storage-" + Guid.NewGuid().ToString("N"));

    public string Path { get; }

    public StoragePaths Paths => new(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

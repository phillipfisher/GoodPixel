using System.Globalization;
using System.Text.Json;
using GoodPixel.Core;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;
using GoodPixel.Formats.Progress;

namespace GoodPixel.Storage.Progress;

public sealed record ProgressSnapshot(ProgressState State, int[] Painted);

public enum ProgressLoadStatus
{
    None,
    Loaded,

    /// <summary>The newest generation was unreadable; an older valid one was used.</summary>
    Recovered,

    /// <summary>Progress exists but belongs to a different package hash or is invalid; nothing was overwritten.</summary>
    Invalid,
}

public sealed record ProgressLoadResult(ProgressLoadStatus Status, ProgressSnapshot? Snapshot);

/// <summary>
/// Player progress per puzzle as generations: progress/&lt;uuid&gt;/g0000000042/{state.json,colored.png} plus a
/// current.json pointer written atomically after both files are durable. One previous valid generation is kept.
/// </summary>
public sealed class ProgressStore
{
    private const string Pointer = "current.json";
    private readonly StoragePaths _paths;

    public ProgressStore(StoragePaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public bool Exists(Guid id) => Generations(_paths.ProgressDir(id)).Count > 0;

    public IEnumerable<Guid> All()
    {
        if (!Directory.Exists(_paths.Progress))
        {
            yield break;
        }

        foreach (var dir in Directory.EnumerateDirectories(_paths.Progress))
        {
            if (Guid.TryParseExact(Path.GetFileName(dir), "D", out var id) && Generations(dir).Count > 0)
            {
                yield return id;
            }
        }
    }

    public void Save(Guid id, ProgressState state, byte[] colored)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(colored);
        var dir = _paths.ProgressDir(id);
        Directory.CreateDirectory(dir);
        var gens = Generations(dir);
        var current = ReadPointer(dir);
        var next = (gens.Count == 0 ? 0 : gens.Max()) + 1;
        var genDir = Path.Combine(dir, GenName(next));
        AtomicFile.TryDeleteDirectory(genDir);
        Directory.CreateDirectory(genDir);
        AtomicFile.WriteAllBytes(Path.Combine(genDir, ProgressCodec.StateFile), ProgressCodec.WriteState(state));
        AtomicFile.WriteAllBytes(Path.Combine(genDir, ProgressCodec.ColoredFile), colored);
        AtomicFile.WriteAllBytes(Path.Combine(dir, Pointer), WritePointer(next));

        // Keep the new generation and the one it replaced; remove everything else.
        foreach (var g in gens)
        {
            if (g != next && g != current)
            {
                AtomicFile.TryDeleteDirectory(Path.Combine(dir, GenName(g)));
            }
        }

        AtomicFile.CleanTemps(dir);
    }

    public void Save(Guid id, ProgressState state, PuzzleImage puzzle, ReadOnlySpan<int> painted) =>
        Save(id, state, ProgressCodec.WriteColored(puzzle, painted));

    public void Delete(Guid id) => AtomicFile.TryDeleteDirectory(_paths.ProgressDir(id));

    public long SizeOf(Guid id) => AtomicFile.DirectorySize(_paths.ProgressDir(id));

    /// <summary>Loads the newest valid generation bound to <paramref name="packageHash"/>.</summary>
    public ProgressLoadResult Load(Guid id, PuzzleImage puzzle, string packageHash)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        var dir = _paths.ProgressDir(id);
        var gens = Generations(dir);
        if (gens.Count == 0)
        {
            return new ProgressLoadResult(ProgressLoadStatus.None, null);
        }

        var pointer = ReadPointer(dir);
        var order = gens.OrderByDescending(g => g == pointer ? long.MaxValue : g).ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var snap = TryRead(Path.Combine(dir, GenName(order[i])), id, puzzle, packageHash);
            if (snap is not null)
            {
                return new ProgressLoadResult(i == 0 ? ProgressLoadStatus.Loaded : ProgressLoadStatus.Recovered, snap);
            }
        }

        return new ProgressLoadResult(ProgressLoadStatus.Invalid, null);
    }

    /// <summary>Reads raw bytes of the current valid generation (for backup) without interpreting them.</summary>
    public (byte[] State, byte[] Colored)? ReadRaw(Guid id, PuzzleImage puzzle, string packageHash)
    {
        var dir = _paths.ProgressDir(id);
        var pointer = ReadPointer(dir);
        foreach (var g in Generations(dir).OrderByDescending(g => g == pointer ? long.MaxValue : g))
        {
            var gd = Path.Combine(dir, GenName(g));
            if (TryRead(gd, id, puzzle, packageHash) is not null)
            {
                return (File.ReadAllBytes(Path.Combine(gd, ProgressCodec.StateFile)), File.ReadAllBytes(Path.Combine(gd, ProgressCodec.ColoredFile)));
            }
        }

        return null;
    }

    internal static ProgressSnapshot? Parse(byte[] stateJson, byte[] coloredPng, Guid id, PuzzleImage puzzle, string packageHash)
    {
        try
        {
            var state = ProgressCodec.ReadState(stateJson, puzzle.Palette.Count);
            if (state.PuzzleId != id || !string.Equals(state.PuzzleHash, packageHash, StringComparison.Ordinal))
            {
                return null;
            }

            var painted = ProgressCodec.ReadColored(puzzle, coloredPng);
            return new ProgressSnapshot(state, painted);
        }
        catch (FormatValidationException)
        {
            return null;
        }
    }

    private static ProgressSnapshot? TryRead(string genDir, Guid id, PuzzleImage puzzle, string hash)
    {
        try
        {
            var statePath = Path.Combine(genDir, ProgressCodec.StateFile);
            var coloredPath = Path.Combine(genDir, ProgressCodec.ColoredFile);
            if (!File.Exists(statePath) || !File.Exists(coloredPath))
            {
                return null;
            }

            return Parse(File.ReadAllBytes(statePath), File.ReadAllBytes(coloredPath), id, puzzle, hash);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string GenName(long g) => "g" + g.ToString("D10", CultureInfo.InvariantCulture);

    private static List<long> Generations(string dir)
    {
        var list = new List<long>();
        if (!Directory.Exists(dir))
        {
            return list;
        }

        foreach (var d in Directory.EnumerateDirectories(dir, "g*"))
        {
            var name = Path.GetFileName(d);
            if (name.Length == 11 && long.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var g))
            {
                list.Add(g);
            }
        }

        return list;
    }

    private static byte[] WritePointer(long g)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("generation", g);
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    private static long ReadPointer(string dir)
    {
        try
        {
            var path = Path.Combine(dir, Pointer);
            if (!File.Exists(path))
            {
                return -1;
            }

            using var doc = StrictJson.Parse(File.ReadAllBytes(path), 1024);
            return doc.RootElement.RequiredInteger("generation");
        }
        catch (FormatValidationException)
        {
            return -1;
        }
        catch (IOException)
        {
            return -1;
        }
    }
}

namespace GoodPixel.Storage;

/// <summary>Crash-safe small-file writes: write a unique temp file, flush to disk, then atomically rename.</summary>
public static class AtomicFile
{
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> content)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(content);
                fs.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public static async Task WriteAllBytesAsync(string path, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await fs.WriteAsync(content, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Removes leftover temp files from interrupted writes.</summary>
    public static void CleanTemps(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var f in Directory.EnumerateFiles(directory, ".*.tmp"))
        {
            TryDelete(f);
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static long DirectorySize(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }

        long total = 0;
        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try
            {
                total += new FileInfo(f).Length;
            }
            catch (IOException)
            {
            }
        }

        return total;
    }
}

/// <summary>Layout of the app-private data directory. Every path is derived from validated IDs only.</summary>
public sealed class StoragePaths
{
    public StoragePaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    public string Downloaded => Path.Combine(Root, "content", "downloaded");

    public string Personal => Path.Combine(Root, "content", "personal");

    public string Progress => Path.Combine(Root, "progress");

    public string Temp => Path.Combine(Root, "temp");

    public string IndexFile => Path.Combine(Root, "index.json");

    public string SettingsFile => Path.Combine(Root, "settings.json");

    public string OfficialStateFile => Path.Combine(Root, "official.json");

    public string Provenance => Path.Combine(Root, "content", "provenance");

    public static string Id(Guid id) => id.ToString("D");

    public string PackageFile(Library.PuzzleStorageSource source, Guid id) => source switch
    {
        Library.PuzzleStorageSource.Downloaded => Path.Combine(Downloaded, Id(id) + ".goodpixel"),
        Library.PuzzleStorageSource.Personal => Path.Combine(Personal, Id(id) + ".goodpixel"),
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    public string ProgressDir(Guid id) => Path.Combine(Progress, Id(id));

    public string ProvenanceFile(string txId) => Path.Combine(Provenance, txId + ".json");

    public void EnsureCreated()
    {
        foreach (var d in new[] { Root, Downloaded, Personal, Progress, Temp, Provenance })
        {
            Directory.CreateDirectory(d);
        }
    }
}

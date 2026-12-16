namespace GoodPixel.App.Services;

/// <summary>Outcome of a user-driven OS file/photo operation.</summary>
public enum FileOpResult
{
    Done,
    Cancelled,
    PermissionDenied,
    Failed,
}

/// <summary>Native save/export surfaces (no imitation pickers).</summary>
public interface IPlatformFiles
{
    /// <summary>Adds a PNG to the photo library using add-only access.</summary>
    Task<FileOpResult> SaveToPhotosAsync(byte[] png, string displayName);

    /// <summary>Lets the user choose where to save a file (Android document creator, iOS Files export).</summary>
    Task<FileOpResult> ExportAsync(string sourcePath, string suggestedName, string mimeType);
}

public static class FileHelpers
{
    public const string PuzzleMime = "application/vnd.goodpixel.puzzle+zip";
    public const string BackupMime = "application/vnd.goodpixel.backup+zip";

    /// <summary>Largest incoming file accepted from the OS (backups can be large; puzzles are checked again by the reader).</summary>
    public const long MaxIncomingBytes = 2L * 1024 * 1024 * 1024;

    public static string IncomingDir
    {
        get
        {
            var d = Path.Combine(FileSystem.Current.CacheDirectory, "incoming");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string ShareDir
    {
        get
        {
            var d = Path.Combine(FileSystem.Current.CacheDirectory, "share");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>Copies at most <see cref="MaxIncomingBytes"/> into a fresh temp file; returns null when too large.</summary>
    public static async Task<string?> CopyBoundedAsync(Stream source, string fileName, CancellationToken ct = default)
    {
        var path = Path.Combine(IncomingDir, Guid.NewGuid().ToString("N") + Path.GetExtension(SafeName(fileName)));
        var buffer = new byte[81920];
        long total = 0;
        await using (var dest = File.Create(path))
        {
            int n;
            while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total += n;
                if (total > MaxIncomingBytes)
                {
                    break;
                }

                await dest.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            }
        }

        if (total > MaxIncomingBytes)
        {
            TryDelete(path);
            return null;
        }

        return path;
    }

    public static string SafeName(string name)
    {
        var n = Path.GetFileName(name ?? string.Empty);
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            n = n.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(n) ? "file" : n.Length > 120 ? n[..120] : n;
    }

    /// <summary>File name for a shared/exported artwork or package: title with unsafe characters removed.</summary>
    public static string FileTitle(string title, string extension)
    {
        var t = SafeName(title).Trim().TrimEnd('.');
        return (t.Length == 0 ? "Good Pixel" : t) + extension;
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static void CleanTempFolders()
    {
        foreach (var dir in new[] { IncomingDir, ShareDir })
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-1))
                {
                    TryDelete(f);
                }
            }
        }
    }
}

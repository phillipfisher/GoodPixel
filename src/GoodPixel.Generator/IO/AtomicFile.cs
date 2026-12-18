namespace GoodPixel.Generator.IO;

/// <summary>Outcome of an atomic, no-overwrite write.</summary>
public enum WriteOutcome
{
    Created,

    /// <summary>The destination already held identical bytes; nothing was changed.</summary>
    Unchanged,
}

/// <summary>
/// Writes immutable files atomically: bytes go to a uniquely named temp file in the destination directory, are flushed,
/// re-read and compared, then moved into place without overwrite. An existing file with different bytes is a conflict;
/// existing published bytes are never modified. Partial temp files are deleted on failure or cancellation.
/// </summary>
public static class AtomicFile
{
    public const string TempPrefix = ".goodpixel-tmp-";

    private static readonly AsyncLocal<Func<Stream, Stream>?> Wrapper = new();

    /// <summary>Test hook (flows with the async context): wraps the temp-file stream, e.g. to simulate a full disk.</summary>
    internal static Func<Stream, Stream>? StreamWrapper
    {
        get => Wrapper.Value;
        set => Wrapper.Value = value;
    }

    public static async Task<WriteOutcome> WriteNewAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        if (File.Exists(full))
        {
            return SameBytes(full, bytes.Span)
                ? WriteOutcome.Unchanged
                : throw Conflict(full);
        }

        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GeneratorException(ErrorKind.Io, "io.create_directory", $"Cannot create directory '{dir}': {ex.Message}", dir, innerException: ex);
        }

        var temp = Path.Combine(dir, TempPrefix + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            await using (var stream = StreamWrapper?.Invoke(fs) ?? fs)
            {
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }

            ct.ThrowIfCancellationRequested();
            if (!SameBytes(temp, bytes.Span))
            {
                throw new GeneratorException(ErrorKind.Io, "io.verify_failed", "Written bytes did not match on re-read.", full);
            }

            try
            {
                File.Move(temp, full, overwrite: false);
            }
            catch (IOException) when (File.Exists(full))
            {
                // Lost a race with another writer: identical content is fine, anything else is a conflict.
                if (SameBytes(full, bytes.Span))
                {
                    return WriteOutcome.Unchanged;
                }

                throw Conflict(full);
            }

            return WriteOutcome.Created;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GeneratorException(ErrorKind.Io, "io.write_failed", $"Cannot write '{full}': {ex.Message}", full, innerException: ex);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    public static bool SameBytes(string path, ReadOnlySpan<byte> expected)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != expected.Length)
        {
            return false;
        }

        return File.ReadAllBytes(path).AsSpan().SequenceEqual(expected);
    }

    private static GeneratorException Conflict(string path) => new(
        ErrorKind.Conflict,
        "output.conflict",
        $"'{path}' already exists with different content. Published packages are immutable; choose a new output path or UUID.",
        path,
        "output");

    private static void TryDelete(string path)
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
}

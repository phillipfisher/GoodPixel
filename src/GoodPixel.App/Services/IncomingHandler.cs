using System.IO.Compression;
using GoodPixel.App.Infrastructure;
using GoodPixel.Formats.Backup;

namespace GoodPixel.App.Services;

/// <summary>
/// Processes files opened in or shared to Good Pixel. Each file was already copied (size-bounded) into the private
/// incoming folder by the platform layer; it is classified, handed to the import or restore flow on the visible
/// page, and always deleted afterwards.
/// </summary>
public static class IncomingHandler
{
    private static bool _draining;

    public static async Task DrainAsync(AppPage fallback)
    {
        if (_draining)
        {
            return;
        }

        _draining = true;
        try
        {
            while (AppServices.Current.Incoming.TryDequeue(out var file))
            {
                try
                {
                    var page = Nav.Top as AppPage ?? fallback;
                    if (IsBackup(file))
                    {
                        await BackupFlow.ReviewFileAsync(page, file.TempPath);
                    }
                    else
                    {
                        await ImportFlow.ImportFileAsync(page, file.TempPath);
                    }
                }
                finally
                {
                    FileHelpers.TryDelete(file.TempPath);
                }
            }
        }
        finally
        {
            _draining = false;
        }
    }

    private static bool IsBackup(IncomingFile file)
    {
        var ext = Path.GetExtension(file.FileName);
        if (ext.Equals(BackupPaths.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (ext.Equals(".goodpixel", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Unknown or missing extension (some providers strip it): look for the backup manifest entry.
        try
        {
            using var zip = ZipFile.OpenRead(file.TempPath);
            return zip.GetEntry(BackupPaths.Manifest) is not null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

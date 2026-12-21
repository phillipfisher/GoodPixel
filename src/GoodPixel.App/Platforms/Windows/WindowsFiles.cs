using Windows.Storage;
using Windows.Storage.Pickers;

namespace GoodPixel.App.Services;

/// <summary>Native Windows save dialogs (FileSavePicker). "Save to Photos" becomes a Save As PNG dialog.</summary>
public sealed class WindowsFiles : IPlatformFiles
{
    public static IPlatformFiles Instance { get; } = new WindowsFiles();

    public async Task<FileOpResult> SaveToPhotosAsync(byte[] png, string displayName)
    {
        var tmp = Path.Combine(FileHelpers.ShareDir, Guid.NewGuid().ToString("N") + ".png");
        try
        {
            await File.WriteAllBytesAsync(tmp, png);
            return await ExportAsync(tmp, FileHelpers.FileTitle(displayName, ".png"), "image/png");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileOpResult.Failed;
        }
        finally
        {
            FileHelpers.TryDelete(tmp);
        }
    }

    public async Task<FileOpResult> ExportAsync(string sourcePath, string suggestedName, string mimeType)
    {
        try
        {
            var window = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as MauiWinUIWindow;
            if (window is null)
            {
                return FileOpResult.Failed;
            }

            var extension = Path.GetExtension(suggestedName);
            if (string.IsNullOrEmpty(extension))
            {
                extension = ExtensionFor(mimeType);
                suggestedName += extension;
            }

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
            };
            picker.FileTypeChoices.Add(DescriptionFor(mimeType), [extension]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window.WindowHandle);

            var target = await picker.PickSaveFileAsync();
            if (target is null)
            {
                return FileOpResult.Cancelled;
            }

            // Writing through the StorageFile keeps this working for picker-granted locations in packaged builds.
            await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using var dest = (await target.OpenAsync(FileAccessMode.ReadWrite)).AsStreamForWrite();
            dest.SetLength(0);
            await source.CopyToAsync(dest);
            await dest.FlushAsync();
            return FileOpResult.Done;
        }
        catch (UnauthorizedAccessException)
        {
            return FileOpResult.PermissionDenied;
        }
        catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.COMException)
        {
            return FileOpResult.Failed;
        }
    }

    internal static string ExtensionFor(string mime) => mime switch
    {
        FileHelpers.PuzzleMime => ".goodpixel",
        FileHelpers.BackupMime => GoodPixel.Formats.Backup.BackupPaths.FileExtension,
        "image/png" => ".png",
        _ => ".bin",
    };

    private static string DescriptionFor(string mime) => mime switch
    {
        FileHelpers.PuzzleMime => "Good Pixel puzzle",
        FileHelpers.BackupMime => "Good Pixel backup",
        "image/png" => "PNG image",
        _ => "File",
    };
}

public static partial class PlatformFilesFactory
{
    public static IPlatformFiles Create() => WindowsFiles.Instance;
}

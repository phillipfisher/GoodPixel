using Foundation;
using Photos;
using UIKit;

namespace GoodPixel.App.Services;

public sealed class IosFiles : IPlatformFiles
{
    public static IPlatformFiles Instance { get; } = new IosFiles();

    public async Task<FileOpResult> SaveToPhotosAsync(byte[] png, string displayName)
    {
        var status = await PHPhotoLibrary.RequestAuthorizationAsync(PHAccessLevel.AddOnly);
        if (status is not (PHAuthorizationStatus.Authorized or PHAuthorizationStatus.Limited))
        {
            return FileOpResult.PermissionDenied;
        }

        var tcs = new TaskCompletionSource<bool>();
        var data = NSData.FromArray(png);
        PHPhotoLibrary.SharedPhotoLibrary.PerformChanges(
            () =>
            {
                var req = PHAssetCreationRequest.CreationRequestForAsset();
                req.AddResource(PHAssetResourceType.Photo, data, new PHAssetResourceCreationOptions { OriginalFilename = displayName + ".png" });
            },
            (ok, _) => tcs.TrySetResult(ok));
        return await tcs.Task ? FileOpResult.Done : FileOpResult.Failed;
    }

    public async Task<FileOpResult> ExportAsync(string sourcePath, string suggestedName, string mimeType)
    {
        var named = Path.Combine(FileHelpers.ShareDir, FileHelpers.SafeName(suggestedName));
        if (!string.Equals(named, sourcePath, StringComparison.Ordinal))
        {
            File.Copy(sourcePath, named, overwrite: true);
        }

        var tcs = new TaskCompletionSource<FileOpResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var picker = new UIDocumentPickerViewController([NSUrl.FromFilename(named)], asCopy: true);
            picker.DidPickDocumentAtUrls += (_, _) => tcs.TrySetResult(FileOpResult.Done);
            picker.WasCancelled += (_, _) => tcs.TrySetResult(FileOpResult.Cancelled);
            var vc = Platform.GetCurrentUIViewController();
            if (vc is null)
            {
                tcs.TrySetResult(FileOpResult.Failed);
                return;
            }

            vc.PresentViewController(picker, true, null);
        });
        return await tcs.Task;
    }
}

public static partial class PlatformFilesFactory
{
    public static IPlatformFiles Create() => IosFiles.Instance;
}

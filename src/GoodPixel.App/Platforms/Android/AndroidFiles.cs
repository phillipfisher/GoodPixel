using Android.App;
using Android.Content;
using Android.Provider;

namespace GoodPixel.App.Services;

public sealed class AndroidFiles : IPlatformFiles
{
    public const int CreateDocumentRequest = 4711;
    private static TaskCompletionSource<Android.Net.Uri?>? _pendingCreate;

    public static IPlatformFiles Instance { get; } = new AndroidFiles();

    public async Task<FileOpResult> SaveToPhotosAsync(byte[] png, string displayName)
    {
        var resolver = Platform.AppContext.ContentResolver;
        if (resolver is null)
        {
            return FileOpResult.Failed;
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var status = await Permissions.RequestAsync<Permissions.StorageWrite>();
            if (status != PermissionStatus.Granted)
            {
                return FileOpResult.PermissionDenied;
            }
        }

        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, FileHelpers.FileTitle(displayName, ".png"));
        values.Put(MediaStore.IMediaColumns.MimeType, "image/png");
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            values.Put(MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryPictures + "/Good Pixel");
            values.Put(MediaStore.IMediaColumns.IsPending, 1);
        }

        var collection = OperatingSystem.IsAndroidVersionAtLeast(29)
            ? MediaStore.Images.Media.GetContentUri(MediaStore.VolumeExternalPrimary)
            : MediaStore.Images.Media.ExternalContentUri;
        var uri = collection is null ? null : resolver.Insert(collection, values);
        if (uri is null)
        {
            return FileOpResult.Failed;
        }

        try
        {
            await using (var s = resolver.OpenOutputStream(uri))
            {
                if (s is null)
                {
                    throw new IOException("No output stream");
                }

                await s.WriteAsync(png);
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                var done = new ContentValues();
                done.Put(MediaStore.IMediaColumns.IsPending, 0);
                resolver.Update(uri, done, null, null);
            }

            return FileOpResult.Done;
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception)
        {
            resolver.Delete(uri, null, null);
            return FileOpResult.Failed;
        }
    }

    public async Task<FileOpResult> ExportAsync(string sourcePath, string suggestedName, string mimeType)
    {
        var activity = Platform.CurrentActivity;
        if (activity is null)
        {
            return FileOpResult.Failed;
        }

        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(mimeType.StartsWith("application/vnd.goodpixel", StringComparison.Ordinal) ? "application/octet-stream" : mimeType);
        intent.PutExtra(Intent.ExtraTitle, suggestedName);
        _pendingCreate?.TrySetResult(null);
        var tcs = new TaskCompletionSource<Android.Net.Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingCreate = tcs;
        activity.StartActivityForResult(intent, CreateDocumentRequest);
        var uri = await tcs.Task;
        if (uri is null)
        {
            return FileOpResult.Cancelled;
        }

        try
        {
            await using var dest = activity.ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("No output stream");
            await using var src = File.OpenRead(sourcePath);
            await src.CopyToAsync(dest);
            return FileOpResult.Done;
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception or UnauthorizedAccessException)
        {
            try
            {
                DocumentsContract.DeleteDocument(activity.ContentResolver!, uri);
            }
            catch (Java.Lang.Exception)
            {
            }

            return FileOpResult.Failed;
        }
    }

    internal static void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == CreateDocumentRequest)
        {
            var tcs = _pendingCreate;
            _pendingCreate = null;
            tcs?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
        }
    }
}

public static partial class PlatformFilesFactory
{
    public static IPlatformFiles Create() => AndroidFiles.Instance;
}

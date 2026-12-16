using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using GoodPixel.App.Services;

namespace GoodPixel.App;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataSchemes = ["content", "file"],
    DataMimeTypes = [FileHelpers.PuzzleMime, FileHelpers.BackupMime, "application/zip", "application/octet-stream"])]
[IntentFilter(
    [Intent.ActionSend],
    Categories = [Intent.CategoryDefault],
    DataMimeTypes = [FileHelpers.PuzzleMime, FileHelpers.BackupMime, "application/zip", "application/octet-stream"])]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (savedInstanceState is null)
        {
            HandleIntent(Intent);
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleIntent(intent);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        AndroidFiles.OnActivityResult(requestCode, resultCode, data);
    }

    private void HandleIntent(Intent? intent)
    {
        Android.Net.Uri? uri = intent?.Action switch
        {
            Intent.ActionView => intent.Data,
            Intent.ActionSend => OperatingSystem.IsAndroidVersionAtLeast(33)
                ? (Android.Net.Uri?)intent.GetParcelableExtra(Intent.ExtraStream, Java.Lang.Class.FromType(typeof(Android.Net.Uri)))
#pragma warning disable CA1422
                : (Android.Net.Uri?)intent.GetParcelableExtra(Intent.ExtraStream),
#pragma warning restore CA1422
            _ => null,
        };
        if (uri is null)
        {
            return;
        }

        var resolver = ContentResolver;
        var name = DisplayName(uri) ?? uri.LastPathSegment ?? "file";
        _ = Task.Run(async () =>
        {
            try
            {
                await using var s = resolver?.OpenInputStream(uri);
                if (s is null)
                {
                    return;
                }

                var path = await FileHelpers.CopyBoundedAsync(s, name);
                if (path is not null)
                {
                    AppServices.Current.Incoming.Enqueue(new IncomingFile(name, path));
                }
            }
            catch (Exception ex) when (ex is IOException or Java.Lang.Exception or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex);
            }
        });
    }

    private string? DisplayName(Android.Net.Uri uri)
    {
        try
        {
            using var c = ContentResolver?.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
            if (c is not null && c.MoveToFirst())
            {
                var i = c.GetColumnIndex(IOpenableColumns.DisplayName);
                return i >= 0 ? c.GetString(i) : null;
            }
        }
        catch (Java.Lang.Exception)
        {
        }

        return null;
    }
}

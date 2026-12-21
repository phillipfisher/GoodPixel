using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace GoodPixel.App.Services;

/// <summary>Collects .goodpixel / backup files that Windows hands to the app (double-click, "Open with", command line).</summary>
internal static class WindowsActivation
{
    public static void HandleLaunch()
    {
        var paths = new List<string>();
        try
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind == ExtendedActivationKind.File && activation.Data is IFileActivatedEventArgs files)
            {
                paths.AddRange(files.Files.OfType<IStorageFile>().Select(f => f.Path));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }

        if (paths.Count == 0)
        {
            paths.AddRange(Environment.GetCommandLineArgs().Skip(1).Where(IsCandidate));
        }

        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Enqueue(path);
        }
    }

    public static bool IsCandidate(string arg) =>
        !arg.StartsWith('-') && !arg.StartsWith('/') && File.Exists(arg);

    /// <summary>Writes an unhandled exception to a local log (never sent anywhere) to aid support.</summary>
    public static void LogCrash(Exception? ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoodPixel", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"{DateTimeOffset.Now:O}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception logEx) when (logEx is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Enqueue(string path)
    {
        var name = Path.GetFileName(path);
        _ = Task.Run(async () =>
        {
            try
            {
                await using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var copy = await FileHelpers.CopyBoundedAsync(s, name);
                if (copy is not null)
                {
                    // The service may not exist yet this early; wait for it to be created.
                    for (var i = 0; i < 100 && AppServices.Current is null; i++)
                    {
                        await Task.Delay(100);
                    }

                    AppServices.Current?.Incoming.Enqueue(new IncomingFile(name, copy));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex);
            }
        });
    }
}

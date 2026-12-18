using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Resources.Strings;
using GoodPixel.Storage.Backup;

namespace GoodPixel.App.Services;

/// <summary>Restore entry point shared by Settings › Backup &amp; Restore and files opened with Good Pixel.</summary>
public static class BackupFlow
{
    /// <summary>
    /// Validates the backup at <paramref name="path"/>, shows the review page and returns once the user merged or
    /// left. The caller owns (and deletes) the file; it stays open until this returns.
    /// </summary>
    public static async Task ReviewFileAsync(AppPage page, string path, string? displayName = null)
    {
        FileStream? stream = null;
        try
        {
            RestorePlan? plan = null;
            long size = 0;
            plan = await page.BusyAsync(AppResources.ReadingBackup, async () =>
            {
                // Official packages in a backup are recognised by the content library's file listing; refresh it first
                // (best effort: offline or unreachable simply leaves the last known listing).
                await AppServices.Current.CheckForContentAsync(Content.Sync.SyncTrigger.Manual);
                try
                {
                    stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    size = stream.Length;
                    return await AppServices.Current.Backup.PreviewAsync(stream);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Formats.FormatValidationException)
                {
                    return null;
                }
            });
            if (plan is null)
            {
                await page.AlertAsync(Icons.Warning, AppResources.InvalidBackupTitle, AppResources.InvalidBackupMessage);
                return;
            }

            var review = new RestoreReviewPage(plan, displayName ?? Path.GetFileName(path), size);
            await Nav.PushAsync(review);
            await review.Finished;
        }
        finally
        {
            stream?.Dispose();
        }
    }
}

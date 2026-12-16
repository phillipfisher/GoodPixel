using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Resources.Strings;
using GoodPixel.Storage.Library;

namespace GoodPixel.App.Services;

/// <summary>
/// Imports a user-supplied .goodpixel file (from the Create tab picker or opened/shared from another app) and
/// explains every outcome. Nothing in the library changes unless the package fully validates.
/// </summary>
public static class ImportFlow
{
    public static async Task ImportFileAsync(AppPage page, string path)
    {
        var lib = AppServices.Current.Library;
        var result = await page.BusyAsync(AppResources.Importing, async () =>
        {
            try
            {
                var length = new FileInfo(path).Length;
                if (length > lib.PersonalPackageLimit)
                {
                    return new ImportResult(ImportStatus.TooLarge);
                }

                var bytes = await File.ReadAllBytesAsync(path);
                return await lib.ImportPackageAsync(bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });

        if (result is null)
        {
            await page.AlertAsync(Icons.Warning, AppResources.ImportFailedTitle, AppResources.ImportReadFailed);
            return;
        }

        await ShowResultAsync(page, result);
    }

    public static async Task ShowResultAsync(AppPage page, ImportResult result)
    {
        switch (result.Status)
        {
            case ImportStatus.Added:
            case ImportStatus.AlreadyPresent:
                var id = result.PuzzleId!.Value;
                var title = AppServices.Current.Library.CreationItems().FirstOrDefault(i => i.PuzzleId == id)?.Title ?? string.Empty;
                var added = result.Status == ImportStatus.Added;
                var choice = await page.ShowDialogAsync(
                    added ? Icons.CheckCircle : Icons.Info,
                    added ? AppResources.ImportedTitle : AppResources.AlreadyImportedTitle,
                    Labels.Format(added ? AppResources.ImportedMessage : AppResources.AlreadyImportedMessage, title),
                    new DialogButton(AppResources.NotNow, IsCancel: true),
                    new DialogButton(AppResources.Play));
                if (choice == 1)
                {
                    await PlayLauncher.OpenAsync(page, id);
                }

                break;
            case ImportStatus.Conflict:
                await page.AlertAsync(Icons.Warning, AppResources.ImportFailedTitle, AppResources.ImportConflict);
                break;
            case ImportStatus.Revoked:
                await page.AlertAsync(Icons.Warning, AppResources.UnavailableTitle, AppResources.RevokedMessage);
                break;
            case ImportStatus.TooLarge:
                await page.AlertAsync(Icons.Warning, AppResources.ImportFailedTitle, AppResources.ImportTooLarge);
                break;
            default:
                await page.AlertAsync(Icons.Warning, AppResources.ImportInvalidTitle, AppResources.ImportInvalid);
                break;
        }
    }
}

using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Formats;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Progress;

namespace GoodPixel.App.Pages;

/// <summary>Opens a puzzle for play (or the finished view), handling every unavailable/invalid state gracefully.</summary>
public static class PlayLauncher
{
    private static bool _opening;

    public static async Task OpenAsync(AppPage from, Guid id)
    {
        if (_opening)
        {
            return;
        }

        _opening = true;
        try
        {
            var lib = AppServices.Current.Library;
            if (lib.Official.IsRevoked(id))
            {
                await from.AlertAsync(Icons.Warning, AppResources.UnavailableTitle, AppResources.RevokedMessage);
                return;
            }

            if (!lib.IsPackageAvailable(id))
            {
                await from.AlertAsync(Icons.CloudDownload, AppResources.NotOnDeviceTitle, AppResources.NotOnDeviceMessage);
                return;
            }

            OpenedPuzzle opened;
            try
            {
                opened = await Task.Run(() => lib.OpenAsync(id));
            }
            catch (Exception ex) when (ex is FormatValidationException or IOException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
            {
                await from.AlertAsync(Icons.Warning, AppResources.OpenFailedTitle, AppResources.OpenFailedMessage);
                return;
            }

            if (opened.LoadStatus == ProgressLoadStatus.Invalid)
            {
                // Unreadable/mismatched progress is never silently overwritten.
                var choice = await from.ShowDialogAsync(
                    Icons.Warning,
                    AppResources.ProgressInvalidTitle,
                    AppResources.ProgressInvalidMessage,
                    new DialogButton(AppResources.Cancel, IsCancel: true),
                    new DialogButton(AppResources.StartOver, DialogStyle.Danger));
                if (choice != 1 || !await DeleteProtection.AllowAsync(from, AppResources.StartOver))
                {
                    return;
                }

                await lib.RestartAsync(id);
                opened = await Task.Run(() => lib.OpenAsync(id));
            }
            else if (opened.LoadStatus == ProgressLoadStatus.Recovered)
            {
                from.Toast(AppResources.ProgressRecovered);
            }

            if (opened.Board.IsComplete)
            {
                await Nav.PushAsync(new CompletionPage(opened.Package, celebrate: false));
            }
            else
            {
                await Nav.PushAsync(new PlayPage(opened.Package, opened.Board, opened.State));
            }
        }
        finally
        {
            _opening = false;
        }
    }
}

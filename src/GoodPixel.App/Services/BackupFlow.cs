using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;

namespace GoodPixel.App.Services;

/// <summary>Backup export and restore review entry points.</summary>
public static class BackupFlow
{
    public static Task ReviewFileAsync(AppPage page, string path) =>
        page.AlertAsync(Icons.Archive, AppResources.RestoreTitle, AppResources.RestoreFromSettings);
}

using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Storage.Backup;

namespace GoodPixel.App.Pages;

/// <summary>Backup &amp; Restore: export a portable file (save or share) or pick one to review and merge. Offline only.</summary>
public sealed class BackupPage : SubPage
{
    private bool _busy;

    public BackupPage()
        : base(AppResources.TabSettings)
    {
        var art = Ui.IconBadge(Icons.Archive, size: 112);
        art.HorizontalOptions = LayoutOptions.Center;
        art.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetIsInAccessibleTree(art, false);
        Add(art);
        Add(Ui.ScreenTitle(AppResources.BackupRestore, AppResources.BackupSubtitle));
        Add(Ui.RowsCard(
            Ui.Row(Icons.FileExport, AppResources.ExportBackup, AppResources.ExportBackupSubtitle, onTap: ExportAsync),
            Ui.Row(Icons.FileImport, AppResources.RestoreBackup, AppResources.RestoreBackupSubtitle, onTap: RestoreAsync)));
        Add(Ui.InfoNote(Icons.Shield, AppResources.NoAccountNote));
        Add(Ui.InfoNote(Icons.Warning, AppResources.BackupPrivacyNote));
    }

    private async Task ExportAsync()
    {
        if (_busy)
        {
            return;
        }

        var how = await ShowSheetAsync(null, AppResources.ExportBackup, new DialogButton(AppResources.SaveToFiles), new DialogButton(AppResources.Share));
        if (how < 0)
        {
            return;
        }

        _busy = true;
        var name = BackupService.SuggestedFileName(DateTimeOffset.Now);
        var path = Path.Combine(FileHelpers.ShareDir, name);
        try
        {
            var ok = await BusyAsync(AppResources.PreparingBackup, async () =>
            {
                try
                {
                    await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                    await AppServices.Current.Backup.ExportAsync(file);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    FileHelpers.TryDelete(path);
                    return false;
                }
            });
            if (!ok)
            {
                await AlertAsync(Icons.Warning, AppResources.BackupFailedTitle, AppResources.BackupFailedMessage);
                return;
            }

            if (how == 0)
            {
                var result = await PlatformFilesFactory.Create().ExportAsync(path, name, FileHelpers.BackupMime);
                FileHelpers.TryDelete(path);
                if (result == FileOpResult.Done)
                {
                    Toast(AppResources.BackupSaved);
                }
                else if (result != FileOpResult.Cancelled)
                {
                    await AlertAsync(Icons.Warning, AppResources.BackupFailedTitle, AppResources.BackupFailedMessage);
                }
            }
            else
            {
                // The share target reads the file after this returns; the temp share folder is cleaned on next launch.
                await Share.Default.RequestAsync(new ShareFileRequest(AppResources.ExportBackup, new ShareFile(path, FileHelpers.BackupMime)));
            }
        }
        catch (FeatureNotSupportedException)
        {
            Toast(AppResources.ActionFailed);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RestoreAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        string? temp = null;
        try
        {
            var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.Android] = [FileHelpers.BackupMime, "application/zip", "application/octet-stream"],
                [DevicePlatform.iOS] = ["com.phillipfisher.goodpixel.backup", "public.zip-archive"],
                [DevicePlatform.MacCatalyst] = ["com.phillipfisher.goodpixel.backup", "public.zip-archive"],
                [DevicePlatform.WinUI] = [GoodPixel.Formats.Backup.BackupPaths.FileExtension],
            });
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = AppResources.RestoreBackup, FileTypes = types });
            if (file is null)
            {
                return;
            }

            temp = await BusyAsync(AppResources.ReadingBackup, async () =>
            {
                try
                {
                    await using var stream = await file.OpenReadAsync();
                    return await FileHelpers.CopyBoundedAsync(stream, file.FileName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            });
            if (temp is null)
            {
                await AlertAsync(Icons.Warning, AppResources.InvalidBackupTitle, AppResources.ImportReadFailed);
                return;
            }

            await BackupFlow.ReviewFileAsync(this, temp, file.FileName);
        }
        catch (PermissionException)
        {
            await AlertAsync(Icons.Warning, AppResources.InvalidBackupTitle, AppResources.ImportReadFailed);
        }
        finally
        {
            if (temp is not null)
            {
                FileHelpers.TryDelete(temp);
            }

            _busy = false;
        }
    }
}

/// <summary>
/// Restore review: file, counts, conflicts and space; merge keeps the best version of every puzzle (never replace-all).
/// Completes <see cref="Finished"/> when the user merges or leaves.
/// </summary>
public sealed class RestoreReviewPage : SubPage
{
    private readonly RestorePlan _plan;
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CheckBox? _settings;
    private bool _merging;

    public RestoreReviewPage(RestorePlan plan, string fileName, long fileBytes)
        : base(AppResources.TabSettings)
    {
        _plan = plan;
        Add(Ui.ScreenTitle(AppResources.RestoreBackup, AppResources.RestoreReviewSubtitle));
        Add(Ui.Card(Ui.Row(Icons.Archive, fileName, Labels.Bytes(fileBytes))));

        var rows = new List<View>
        {
            CountRow(Icons.Image, AppResources.ArtworkToAdd, null, plan.Count(RestoreDecision.Add)),
            CountRow(Icons.CheckCircle, AppResources.ProgressToMerge, null, plan.Count(RestoreDecision.UseIncomingProgress)),
            CountRow(Icons.Refresh, AppResources.AlreadyUpToDate, null, plan.Count(RestoreDecision.KeepLocal)),
        };
        if (plan.Count(RestoreDecision.Conflict) is > 0 and var conflicts)
        {
            rows.Add(CountRow(Icons.Warning, AppResources.RestoreConflicts, AppResources.RestoreConflictsSubtitle, conflicts));
        }

        if (plan.Count(RestoreDecision.Skipped) is > 0 and var skipped)
        {
            rows.Add(CountRow(Icons.Warning, AppResources.RestoreSkipped, AppResources.RestoreSkippedSubtitle, skipped));
        }

        var space = plan.AvailableBytes is { } a
            ? Labels.Format(AppResources.SpaceNeededFormat, Labels.Bytes(plan.BytesNeeded), Labels.Bytes(a))
            : Labels.Bytes(plan.BytesNeeded);
        rows.Add(Ui.Row(Icons.Phone, AppResources.SpaceNeeded, space));
        Add(Ui.RowsCard([.. rows]));

        if (plan.Settings is not null)
        {
            _settings = new CheckBox { IsChecked = true, VerticalOptions = LayoutOptions.Center }.Themed(CheckBox.ColorProperty, Theme.Accent);
            SemanticProperties.SetDescription(_settings, AppResources.RestoreSettings);
            SemanticProperties.SetHint(_settings, AppResources.RestoreSettingsSubtitle);
            var row = Ui.Row(Icons.Gear, AppResources.RestoreSettings, AppResources.RestoreSettingsSubtitle, _settings);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => _settings.IsChecked = !_settings.IsChecked;
            row.GestureRecognizers.Add(tap);
            Add(Ui.Card(row));
        }

        Add(Ui.InfoNote(Icons.Info, AppResources.RestoreMergeNote));
        if (plan.Count(RestoreDecision.Add) + plan.Count(RestoreDecision.UseIncomingProgress) == 0)
        {
            Add(Ui.InfoNote(Icons.CheckCircle, AppResources.RestoreNothingNew));
        }

        var merge = Ui.Primary(AppResources.MergeBackup, MergeAsync);
        if (!plan.HasEnoughSpace)
        {
            var shortBy = plan.BytesNeeded - (plan.AvailableBytes ?? 0);
            Add(Ui.InfoNote(Icons.Warning, Labels.Format(AppResources.RestoreNoSpaceFormat, Labels.Bytes(shortBy))));
            merge.IsEnabled = false;
        }

        Add(merge);
        Add(Ui.Secondary(AppResources.Cancel, OnBackAsync));
    }

    public Task Finished => _finished.Task;

    protected override async Task OnBackAsync()
    {
        if (_merging)
        {
            return;
        }

        await Nav.PopAsync();
        _finished.TrySetResult();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (Nav.Navigation?.NavigationStack.Contains(this) != true)
        {
            _finished.TrySetResult();
        }
    }

    private static Grid CountRow(string icon, string title, string? subtitle, int count)
    {
        var n = Ui.Text(count.ToString(System.Globalization.CultureInfo.CurrentCulture), 20, bold: true);
        n.VerticalOptions = LayoutOptions.Center;
        var row = Ui.Row(icon, title, subtitle, n);
        SemanticProperties.SetDescription(row, $"{title}: {count}");
        AutomationProperties.SetIsInAccessibleTree(row, true);
        return row;
    }

    private async Task MergeAsync()
    {
        if (_merging)
        {
            return;
        }

        _merging = true;
        var applySettings = _settings?.IsChecked == true;
        RestoreSummary? summary;
        try
        {
            summary = await BusyAsync(AppResources.Restoring, async () =>
            {
                try
                {
                    return await AppServices.Current.Backup.ApplyAsync(_plan, applySettings);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Formats.FormatValidationException)
                {
                    return null;
                }
            });
        }
        finally
        {
            _merging = false;
        }

        if (summary is null)
        {
            await AlertAsync(Icons.Warning, AppResources.RestoreFailedTitle, AppResources.RestoreFailedMessage);
            return;
        }

        var lines = new List<string> { Labels.Format(AppResources.RestoreDoneFormat, summary.Added, summary.ProgressRestored, summary.KeptLocal) };
        if (summary.Conflicts > 0)
        {
            lines.Add(Labels.Format(AppResources.RestoreDoneConflictsFormat, summary.Conflicts));
        }

        if (summary.Skipped > 0)
        {
            lines.Add(Labels.Format(AppResources.RestoreDoneSkippedFormat, summary.Skipped));
        }

        if (summary.SettingsApplied)
        {
            lines.Add(AppResources.RestoreDoneSettings);
        }

        await AlertAsync(Icons.CheckCircle, AppResources.RestoreDoneTitle, string.Join("\n", lines));
        await Nav.PopAsync();
        _finished.TrySetResult();
    }
}

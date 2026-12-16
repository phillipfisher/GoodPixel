using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Content.Sync;
using GoodPixel.Core.Library;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Pages;

/// <summary>Downloads &amp; Content: automatic/cellular switches, last successful check, check now and truthful status.</summary>
public sealed class DownloadsPage : SubPage
{
    private readonly Label _lastChecked;
    private readonly Border _statusCard;
    private readonly Label _status;
    private readonly ActivityIndicator _spinner;
    private readonly Button _check;

    public DownloadsPage()
        : base(AppResources.TabSettings)
    {
        var s = AppServices.Current.Settings.Current;
        Add(Ui.ScreenTitle(AppResources.DownloadsContent, AppResources.DownloadsTitleSubtitle, Icons.CloudDownload));
        Add(Ui.RowsCard(
            Views.SettingsRows.Switch(Icons.Download, AppResources.AutomaticDownloads, AppResources.AutomaticDownloadsSubtitle, s.AutomaticDownloads, (x, v) => x with { AutomaticDownloads = v }, out _),
            Views.SettingsRows.Switch(Icons.Antenna, AppResources.CellularDownloads, AppResources.CellularDownloadsSubtitle, s.CellularDownloads, (x, v) => x with { CellularDownloads = v }, out _)));

        _lastChecked = Ui.Text(string.Empty, 17);
        _lastChecked.VerticalOptions = LayoutOptions.Center;

        // Row() gives a bold title; the board shows "Last checked: ..." as a plain line, so swap in our own label.
        var lastRow = Ui.Row(Icons.Calendar, string.Empty);
        lastRow.Children.RemoveAt(1);
        lastRow.Add(_lastChecked, 1);
        Add(Ui.Card(lastRow));

        _spinner = new ActivityIndicator { IsRunning = false, IsVisible = false, WidthRequest = 26, HeightRequest = 26, VerticalOptions = LayoutOptions.Center }.Themed(ActivityIndicator.ColorProperty, Theme.Accent);
        _status = Ui.Text(string.Empty, 15, secondary: true);
        _status.VerticalOptions = LayoutOptions.Center;
        var statusGrid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 12, Padding = new Thickness(16, 14) };
        statusGrid.Add(new Grid { WidthRequest = 26, Children = { new Controls.IconView(Icons.Info, 26) { VerticalOptions = LayoutOptions.Center }, _spinner } }, 0);
        statusGrid.Add(_status, 1);
        _statusCard = Ui.Card(statusGrid);
        SemanticProperties.SetDescription(_statusCard, string.Empty);
        Add(_statusCard);

        _check = Ui.Primary(AppResources.CheckNow, CheckAsync);
        Add(_check);

        var link = new Label { Text = AppResources.ManageStorage, FontSize = 17, TextDecorations = TextDecorations.Underline, HorizontalTextAlignment = TextAlignment.Center, Padding = new Thickness(0, 8) }
            .Themed(Label.TextColorProperty, Theme.Accent);
        Ui.MakeButton(link, AppResources.ManageStorage, () => Nav.PushAsync(new StoragePage()));
        Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children = { Ui.Text(AppResources.DownloadsPauseNote, 16, secondary: true, align: TextAlignment.Center), link },
        });
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AppServices.Current.SyncStatusChanged += OnSyncChanged;
        Connectivity.Current.ConnectivityChanged += OnConnectivity;
        Refresh();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        AppServices.Current.SyncStatusChanged -= OnSyncChanged;
        Connectivity.Current.ConnectivityChanged -= OnConnectivity;
    }

    private void OnSyncChanged(object? sender, EventArgs e) => Dispatcher.Dispatch(Refresh);

    private void OnConnectivity(object? sender, ConnectivityChangedEventArgs e) => Dispatcher.Dispatch(Refresh);

    private async Task CheckAsync()
    {
        _check.IsEnabled = false;
        try
        {
            await Task.Run(() => AppServices.Current.CheckForContentAsync(SyncTrigger.Manual));
        }
        finally
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var svc = AppServices.Current;
        _lastChecked.Text = Labels.Format(AppResources.LastCheckedFormat, Labels.When(svc.Library.Official.LastSuccessfulCheck));
        var running = svc.SyncStatus.Phase == SyncPhase.Running;
        _spinner.IsVisible = _spinner.IsRunning = running;
        _check.IsEnabled = !running;
        var text = StatusText(svc);
        _status.Text = text ?? string.Empty;
        _statusCard.IsVisible = text is not null;
    }

    private static string? StatusText(AppServices svc)
    {
        if (!svc.Sync.IsConfigured)
        {
            return AppResources.SyncNotConfigured;
        }

        var state = svc.SyncStatus;
        if (state.Phase == SyncPhase.Running)
        {
            return AppResources.Checking;
        }

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            return AppResources.SyncOffline;
        }

        if (state.Phase == SyncPhase.Error)
        {
            return AppResources.SyncError;
        }

        return state.LastReport is { } r ? Describe(r) : null;
    }

    private static string? Describe(SyncReport r)
    {
        switch (r.Status)
        {
            case SyncStatus.Completed or SyncStatus.CompletedWithErrors:
                var lines = new List<string>();
                if (r.Downloaded > 0)
                {
                    lines.Add(Labels.Format(AppResources.SyncDownloadedFormat, r.Downloaded));
                }

                if (r.DeferredForWifi > 0)
                {
                    lines.Add(Labels.Format(AppResources.SyncWaitingWifiFormat, r.DeferredForWifi));
                }

                if (r.DeferredForQuota > 0)
                {
                    lines.Add(Labels.Format(AppResources.SyncWaitingQuotaFormat, r.DeferredForQuota));
                }

                if (r.PendingConfirmation > 0)
                {
                    lines.Add(Labels.Format(AppResources.SyncPendingFormat, r.PendingConfirmation));
                }

                if (r.Status == SyncStatus.CompletedWithErrors)
                {
                    lines.Add(AppResources.SyncPartial);
                }

                return lines.Count == 0 ? AppResources.SyncUpToDate : string.Join("\n", lines);
            case SyncStatus.Offline:
                return AppResources.SyncOffline;
            case SyncStatus.WifiRequired:
                return AppResources.SyncWifiRequired;
            case SyncStatus.GatewaysUnavailable:
                return AppResources.SyncGatewaysUnavailable;
            case SyncStatus.AlreadyRunning:
                return AppResources.Checking;
            case SyncStatus.NotConfigured:
                return AppResources.SyncNotConfigured;
            default:
                return null;
        }
    }
}

/// <summary>Manage Storage: real usage breakdown, download quota, available disk and explicit clean-up actions.</summary>
public sealed class StoragePage : SubPage
{
    private static readonly Color BundledColor = Color.FromArgb("#8B5CF6");
    private static readonly Color DownloadedColor = Color.FromArgb("#0EA5E9");
    private static readonly Color PersonalColor = Color.FromArgb("#22C55E");
    private static readonly Color ProgressColor = Color.FromArgb("#FACC15");

    private readonly VerticalStackLayout _body = new() { Spacing = Theme.Gap + 4 };

    public StoragePage()
        : base(AppResources.TabSettings)
    {
        Add(Ui.ScreenTitle(AppResources.ManageStorage, AppResources.StorageSubtitle, Icons.Database));
        Add(_body);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AppServices.Current.Library.Changed += OnLibraryChanged;
        Build();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        AppServices.Current.Library.Changed -= OnLibraryChanged;
    }

    private void OnLibraryChanged(object? sender, EventArgs e) => Dispatcher.Dispatch(Build);

    private void Build()
    {
        var lib = AppServices.Current.Library;
        var usage = lib.GetUsage();
        var total = usage.Bundled + usage.Downloaded + usage.Personal + usage.Progress;
        _body.Clear();

        (string Label, long Bytes, Color Color)[] parts =
        [
            (AppResources.BundledPuzzles, usage.Bundled, BundledColor),
            (AppResources.DownloadedPuzzles, usage.Downloaded, DownloadedColor),
            (AppResources.PersonalCreations, usage.Personal, PersonalColor),
            (AppResources.Progress, usage.Progress, ProgressColor),
        ];
        var bar = new Grid { HeightRequest = 22, ColumnSpacing = 0 };
        foreach (var p in parts.Where(p => p.Bytes > 0))
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(p.Bytes, total / 100.0), GridUnitType.Star)));
            bar.Add(new BoxView { Color = p.Color }, bar.ColumnDefinitions.Count - 1);
        }

        if (bar.ColumnDefinitions.Count == 0)
        {
            bar.Add(new BoxView().Themed(BoxView.ColorProperty, Theme.SurfaceAlt));
        }

        var barFrame = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 11 }, Content = bar };
        AutomationProperties.SetIsInAccessibleTree(barFrame, false);
        var summary = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(18, 16) };
        summary.Add(Ui.Title(Labels.Format(AppResources.StorageUsedFormat, Labels.Bytes(total)), 26, TextAlignment.Start));
        summary.Add(barFrame);
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                summary.Add(new BoxView { HeightRequest = 1 }.Themed(BoxView.ColorProperty, Theme.Divider));
            }

            var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 12 };
            row.Add(new BoxView { WidthRequest = 20, HeightRequest = 20, CornerRadius = 4, Color = parts[i].Color, VerticalOptions = LayoutOptions.Center }, 0);
            row.Add(Ui.Text(parts[i].Label, 16), 1);
            row.Add(Ui.Text(Labels.Bytes(parts[i].Bytes), 16, secondary: true), 2);
            SemanticProperties.SetDescription(row, $"{parts[i].Label}, {Labels.Bytes(parts[i].Bytes)}");
            AutomationProperties.SetIsInAccessibleTree(row, true);
            summary.Add(row);
        }

        _body.Add(Ui.Card(summary));

        var quota = AppServices.Current.Settings.Current.DownloadQuotaBytes;
        var pillLabel = Ui.Text(QuotaLabel(quota), 16, bold: true);
        pillLabel.VerticalOptions = LayoutOptions.Center;
        var pill = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            StrokeThickness = 1,
            Padding = new Thickness(14, 8),
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                Children = { pillLabel, new Controls.IconView(Icons.ChevronDown, 18) { VerticalOptions = LayoutOptions.Center } },
            },
        }.Themed(Border.StrokeProperty, Theme.Divider).Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        var limitRow = Ui.Row(Icons.Database, AppResources.DownloadLimit, AppResources.DownloadLimitSubtitle, pill, PickQuotaAsync);
        SemanticProperties.SetDescription(limitRow, $"{AppResources.DownloadLimit}, {QuotaLabel(quota)}. {AppResources.DownloadLimitSubtitle}");
        var available = Ui.Text(usage.AvailableDisk is { } a ? Labels.Bytes(a) : AppResources.Unknown, 16, bold: true);
        available.VerticalOptions = LayoutOptions.Center;
        _body.Add(Ui.RowsCard(limitRow, Ui.Row(Icons.Phone, AppResources.AvailableStorage, accessory: available)));
        _body.Add(Ui.Text(AppResources.StorageLimitNote, 15, secondary: true, align: TextAlignment.Center));

        var downloads = lib.Entries.Count(e => e.Source == Storage.Library.PuzzleStorageSource.Downloaded && e.PackageBytes > 0);
        var creations = lib.CreationItems().Count;
        _body.Add(Ui.RowsCard(
            Ui.Row(Icons.Trash, AppResources.RemoveDownloads, Summary(downloads, usage.Downloaded), onTap: () => Nav.PushAsync(new RemoveDownloadsPage()), danger: true),
            Ui.Row(Icons.Trash, AppResources.ManagePersonalCreations, Summary(creations, usage.Personal), onTap: () => Nav.PushAsync(new CreationsPage()), danger: true),
            Ui.Row(Icons.Trash, AppResources.ClearCompleted, AppResources.ClearCompletedSubtitle, onTap: ClearCompletedAsync, danger: true)));
    }

    private static string Summary(int count, long bytes) =>
        Labels.Format(AppResources.CreationsSummaryFormat, Labels.Plural(count, AppResources.PuzzlesOne, AppResources.PuzzlesOther), Labels.Bytes(bytes));

    private static string QuotaLabel(long? q) => q is { } v ? Labels.Bytes(v) : AppResources.Unlimited;

    private async Task PickQuotaAsync()
    {
        var choices = Storage.Settings.AppSettings.QuotaChoices;
        var current = AppServices.Current.Settings.Current.DownloadQuotaBytes;
        var index = await ShowChoiceAsync(AppResources.DownloadLimit, choices.Select(QuotaLabel).ToList(), choices.ToList().IndexOf(current));
        if (index < 0 || choices[index] == current)
        {
            return;
        }

        var q = choices[index];
        AppServices.Current.Settings.Update(s => s with { DownloadQuotaBytes = q });
        Build();
        if (q is { } limit && AppServices.Current.Library.DownloadedBytes > limit)
        {
            await AlertAsync(Icons.Database, AppResources.DownloadLimit, AppResources.QuotaBelowUsage);
        }
    }

    private async Task ClearCompletedAsync()
    {
        var completed = AppServices.Current.Library.Items().Count(i => i.Status == ProgressStatus.Completed);
        if (completed == 0)
        {
            await AlertAsync(Icons.CheckCircle, AppResources.NoCompletedTitle, AppResources.NothingCompletedMessage);
            return;
        }

        var ok = await ShowDialogAsync(
            Icons.Trash,
            AppResources.ClearCompletedTitle,
            AppResources.ClearCompletedMessage,
            new DialogButton(AppResources.Cancel, IsCancel: true),
            new DialogButton(AppResources.ClearCompletedButton, DialogStyle.Danger)) == 1;
        if (!ok)
        {
            return;
        }

        try
        {
            var n = await AppServices.Current.Library.ClearCompletedAsync();
            Toast(Labels.Format(AppResources.ClearedFormat, n));
        }
        catch (IOException)
        {
            Toast(AppResources.ActionFailed);
        }

        Build();
    }
}

/// <summary>Multi-select list of cached official packages with size and progress; removal keeps progress.</summary>
public sealed class RemoveDownloadsPage : SubPage
{
    private readonly HashSet<Guid> _selected = [];
    private readonly VerticalStackLayout _body = new() { Spacing = Theme.Gap };
    private bool _busy;

    public RemoveDownloadsPage()
        : base(AppResources.TabSettings)
    {
        Add(Ui.ScreenTitle(AppResources.RemoveDownloads, AppResources.RemoveDownloadsSubtitle, Icons.Trash));
        Add(_body);
        Build();
    }

    private static List<(LibraryItem Item, long Bytes)> Downloads()
    {
        var lib = AppServices.Current.Library;
        return lib.Items()
            .Where(i => i.Source == PuzzleSource.Downloaded && lib.IsPackageAvailable(i.PuzzleId))
            .Select(i => (i, lib.Find(i.PuzzleId)?.PackageBytes ?? 0))
            .OrderByDescending(x => x.Item2)
            .ToList();
    }

    private void Build()
    {
        _body.Clear();
        var items = Downloads();
        _selected.IntersectWith(items.Select(i => i.Item.PuzzleId));
        if (items.Count == 0)
        {
            _body.Add(EmptyState.Create(Icons.CloudDownload, AppResources.NoDownloadsTitle, AppResources.NoDownloadsText));
            return;
        }

        var rows = new List<View>();
        foreach (var (item, bytes) in items)
        {
            var id = item.PuzzleId;
            var box = new CheckBox { IsChecked = _selected.Contains(id), VerticalOptions = LayoutOptions.Center }.Themed(CheckBox.ColorProperty, Theme.Accent);
            var thumb = new Controls.PuzzleThumb { Item = item, WidthRequest = 56, HeightRequest = 56, VerticalOptions = LayoutOptions.Center };
            AutomationProperties.SetIsInAccessibleTree(thumb, false);
            var texts = new VerticalStackLayout
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                Children = { Ui.Text(item.Title, 17, bold: true), Ui.Text($"{Labels.Bytes(bytes)} \u2022 {Labels.Of(item.Status)}", 14, secondary: true) },
            };
            var grid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 10, Padding = new Thickness(8, 8, 12, 8) };
            grid.Add(box, 0);
            grid.Add(thumb, 1);
            grid.Add(texts, 2);
            box.CheckedChanged += (_, e) =>
            {
                if (e.Value)
                {
                    _selected.Add(id);
                }
                else
                {
                    _selected.Remove(id);
                }

                UpdateButton();
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => box.IsChecked = !box.IsChecked;
            grid.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(box, $"{item.Title}, {Labels.Bytes(bytes)}, {Labels.Of(item.Status)}");
            rows.Add(grid);
        }

        _body.Add(Ui.RowsCard([.. rows]));
        _body.Add(Ui.Soft(AppResources.SelectAll, () =>
        {
            foreach (var r in rows)
            {
                ((CheckBox)((Grid)r).Children[0]).IsChecked = true;
            }

            return Task.CompletedTask;
        }));
        _removeButton = Ui.Danger(string.Empty, RemoveAsync);
        _body.Add(_removeButton);
        UpdateButton();
    }

    private Button? _removeButton;

    private long SelectedBytes() => Downloads().Where(d => _selected.Contains(d.Item.PuzzleId)).Sum(d => d.Bytes);

    private void UpdateButton()
    {
        if (_removeButton is null)
        {
            return;
        }

        _removeButton.IsEnabled = _selected.Count > 0;
        _removeButton.Text = _selected.Count > 0 ? Labels.Format(AppResources.RemoveSelectedFormat, Labels.Bytes(SelectedBytes())) : AppResources.SelectToRemove;
    }

    private async Task RemoveAsync()
    {
        if (_busy || _selected.Count == 0)
        {
            return;
        }

        var bytes = SelectedBytes();
        var ok = await ShowDialogAsync(
            Icons.Trash,
            AppResources.RemoveDownloadsTitle,
            Labels.Format(AppResources.RemoveDownloadsMessageFormat, Labels.Bytes(bytes)),
            new DialogButton(AppResources.Cancel, IsCancel: true),
            new DialogButton(AppResources.Remove, DialogStyle.Danger)) == 1;
        if (!ok)
        {
            return;
        }

        _busy = true;
        try
        {
            var freed = await AppServices.Current.Library.RemoveDownloadsAsync(_selected.ToList());
            _selected.Clear();
            Toast(Labels.Format(AppResources.FreedFormat, Labels.Bytes(freed)));
        }
        catch (IOException)
        {
            Toast(AppResources.ActionFailed);
        }
        finally
        {
            _busy = false;
            Build();
        }
    }
}

/// <summary>Centered icon, title and message card for empty lists, with an optional action.</summary>
public static class EmptyState
{
    public static View Create(string icon, string title, string text, View? action = null)
    {
        var badge = Ui.IconBadge(icon, size: 72);
        badge.HorizontalOptions = LayoutOptions.Center;
        var stack = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(22, 28),
            Children = { badge, Ui.Title(title, 22), Ui.Text(text, 15, secondary: true, align: TextAlignment.Center) },
        };
        if (action is not null)
        {
            action.Margin = new Thickness(0, 8, 0, 0);
            stack.Add(action);
        }

        return Ui.Card(stack);
    }
}

using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Core.Library;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Views;

/// <summary>
/// My Artwork: started/completed puzzles plus all personal imports and creations (shown immediately), filter chips,
/// Recent default sort, long-press (or the accessible "more" button) for Continue/View, Restart and Delete.
/// </summary>
public sealed class ArtworkView : TabView
{
    private const double MinTileWidth = 112;
    private readonly CollectionView _list;
    private readonly GridItemsLayout _layout = new(2, ItemsLayoutOrientation.Vertical);
    private readonly HorizontalStackLayout _chips = new() { Spacing = 8, Padding = new Thickness(Theme.PagePadding - 10, 2) };
    private readonly Label _sortLabel;
    private readonly Grid _empty;
    private readonly ArtView _emptyArt = new() { HeightRequest = 170, WidthRequest = 170, HorizontalOptions = LayoutOptions.Center };
    private readonly Label _emptyTitle;
    private readonly Label _emptyText;
    private readonly Button _emptyButton;
    private readonly View _emptyFooter;
    private ProgressStatus? _status;
    private LibrarySort _sort = LibrarySort.RecentlyPlayed;
    private bool _dirty = true;
    private bool _emptyArtLoaded;

    public ArtworkView()
    {
        _sortLabel = Ui.Text(string.Empty, 15, bold: true);
        _sortLabel.VerticalOptions = LayoutOptions.Center;
        var sortPill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(14, 8),
            MinimumHeightRequest = Theme.MinTouch - 4,
            HorizontalOptions = LayoutOptions.Start,
            Margin = new Thickness(6, 0),
            Content = new HorizontalStackLayout { Spacing = 6, Children = { _sortLabel, new IconView(Icons.ChevronDown, 18) { VerticalOptions = LayoutOptions.Center } } },
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        Ui.MakeButton(sortPill, AppResources.Sort, OpenSortAsync);
        var chipScroll = new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _chips };
        var controls = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 4, 0, 6), Children = { chipScroll, sortPill } };

        _emptyTitle = Ui.Title(string.Empty, 24);
        _emptyTitle.HorizontalTextAlignment = TextAlignment.Center;
        _emptyText = Ui.Text(string.Empty, 16, secondary: true);
        _emptyText.HorizontalTextAlignment = TextAlignment.Center;
        _emptyButton = Ui.Primary(AppResources.DiscoverPuzzles, () =>
        {
            (this.FindAppPage() as MainPage)?.Select(0);
            return Task.CompletedTask;
        });
        _emptyButton.HorizontalOptions = LayoutOptions.Center;
        _emptyButton.Padding = new Thickness(28, 0);
        AutomationProperties.SetIsInAccessibleTree(_emptyArt, false);
        var emptyStack = new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(32, 24, 32, 12),
            Children = { _emptyArt, _emptyTitle, _emptyText, _emptyButton },
        };
        _emptyFooter = new LandscapeFooter(120) { VerticalOptions = LayoutOptions.End };
        _empty = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)], IsVisible = false };
        _empty.Add(new ScrollView { Content = emptyStack }, 0, 0);
        _empty.Add(_emptyFooter, 0, 1);

        _list = new CollectionView
        {
            ItemsLayout = _layout,
            Header = controls,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() => new PuzzleTile(OpenAsync, ActionsAsync, ActionsAsync, artworkStyle: true)),
            Margin = new Thickness(Theme.PagePadding - 6, 0),
        };
        _list.SizeChanged += (_, _) =>
        {
            if (_list.Width > 0)
            {
                _layout.Span = Math.Clamp((int)(_list.Width / MinTileWidth), 2, 8);
            }
        };
        var root = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        root.Add(_list, 0, 0);
        Grid.SetRowSpan(_list, 2);
        root.Add(_empty, 0, 1);
        Content = root;
        UpdateControls();
    }

    public override void LibraryReady()
    {
        AppServices.Current.Library.Changed += (_, _) => Dispatcher.Dispatch(() =>
        {
            _dirty = true;
            if (IsVisible)
            {
                Refresh();
            }
        });
        Refresh(force: true);
    }

    public override void Shown() => Refresh(force: true);

    public override void Reselected()
    {
        if (_list.ItemsSource is IReadOnlyList<LibraryItem> { Count: > 0 })
        {
            _list.ScrollTo(0, position: ScrollToPosition.Start, animate: !Motion.Reduced);
        }
    }

    private void Refresh(bool force = false)
    {
        if (!AppServices.Current.Ready.IsCompletedSuccessfully || (!_dirty && !force))
        {
            return;
        }

        _dirty = false;
        var all = AppServices.Current.Library.ArtworkItems();
        var items = new LibraryQuery { Status = _status, Sort = _sort }.Apply(all);
        _list.ItemsSource = items;
        var none = all.Count == 0;
        _list.IsVisible = !none;
        _empty.IsVisible = items.Count == 0;
        if (items.Count == 0)
        {
            // With artwork but an empty filter, keep the chips usable above the message.
            Grid.SetRow(_empty, none ? 0 : 1);
            Grid.SetRowSpan(_empty, none ? 2 : 1);
            _empty.Margin = none ? 0 : new Thickness(0, 120, 0, 0);
            _emptyTitle.Text = none ? AppResources.ArtworkEmptyTitle : _status == ProgressStatus.Completed ? AppResources.NoCompletedTitle : AppResources.NoInProgressTitle;
            _emptyText.Text = none ? AppResources.ArtworkEmptyText : AppResources.ArtworkFilterEmptyText;
            _emptyButton.IsVisible = none;
            _emptyArt.IsVisible = none;
            _emptyFooter.IsVisible = none;
            if (none)
            {
                _ = LoadEmptyArtAsync();
            }
        }

        UpdateControls();
    }

    private async Task LoadEmptyArtAsync()
    {
        if (_emptyArtLoaded)
        {
            return;
        }

        _emptyArtLoaded = true;
        try
        {
            var lib = AppServices.Current.Library;
            var cow = lib.DiscoverItems().Where(i => i.Source == PuzzleSource.Bundled).OrderBy(i => i.Difficulty).FirstOrDefault();
            if (cow is null)
            {
                _emptyArt.IsVisible = false;
                return;
            }

            var opened = await Task.Run(() => lib.OpenAsync(cow.PuzzleId));
            _emptyArt.Image = opened.Package.Image;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Formats.FormatValidationException or KeyNotFoundException)
        {
            _emptyArt.IsVisible = false;
        }
    }

    private void UpdateControls()
    {
        _chips.Clear();
        (ProgressStatus? Status, string Text, string Icon)[] chips =
        [
            (null, AppResources.All, Icons.Squares),
            (ProgressStatus.InProgress, Labels.Of(ProgressStatus.InProgress), Icons.Refresh),
            (ProgressStatus.Completed, Labels.Of(ProgressStatus.Completed), Icons.CheckCircle),
        ];
        foreach (var c in chips)
        {
            var status = c.Status;
            _chips.Add(Ui.Chip(c.Text, _status == status, () =>
            {
                _status = status;
                Refresh(force: true);
                return Task.CompletedTask;
            }, c.Icon));
        }

        _sortLabel.Text = Labels.Format(AppResources.SortFormat, Labels.Of(_sort));
    }

    private async Task OpenSortAsync()
    {
        if (this.FindAppPage() is not { } page)
        {
            return;
        }

        LibrarySort[] sorts = [LibrarySort.RecentlyPlayed, LibrarySort.TitleAscending, LibrarySort.Newest, LibrarySort.Oldest, LibrarySort.Easiest, LibrarySort.Hardest];
        var choice = await page.ShowSheetAsync(null, AppResources.Sort, sorts.Select(s => new DialogButton(s == _sort ? Labels.Format(AppResources.A11ySelected, Labels.Of(s)) : Labels.Of(s))).ToArray());
        if (choice >= 0)
        {
            _sort = sorts[choice];
            Refresh(force: true);
        }
    }

    private async Task OpenAsync(LibraryItem item)
    {
        if (this.FindAppPage() is { } page)
        {
            await PlayLauncher.OpenAsync(page, item.PuzzleId);
        }
    }

    private async Task ActionsAsync(LibraryItem item)
    {
        if (this.FindAppPage() is { } page)
        {
            await ArtworkActions.ShowMenuAsync(page, item);
        }
    }
}

/// <summary>Shared artwork menu and Restart/Delete confirmations that state the exact consequence for the item's source.</summary>
public static class ArtworkActions
{
    /// <summary>
    /// Long-press / "more" menu: Continue (or View Artwork), Restart, Export Puzzle, Delete. An unstarted puzzle has
    /// nothing to restart or delete, so it offers only Play and Export Puzzle.
    /// </summary>
    public static async Task ShowMenuAsync(AppPage page, LibraryItem item)
    {
        var preview = new PuzzleThumb { Item = item, HeightRequest = 220, WidthRequest = 220, HorizontalOptions = LayoutOptions.Center };
        AutomationProperties.SetIsInAccessibleTree(preview, false);
        if (item.Status == ProgressStatus.NotStarted)
        {
            var pick = await page.ShowSheetAsync(preview, item.Title, new DialogButton(AppResources.Play), new DialogButton(AppResources.ExportPuzzle));
            if (pick == 0)
            {
                await PlayLauncher.OpenAsync(page, item.PuzzleId);
            }
            else if (pick == 1)
            {
                await ExportPuzzleAsync(page, item);
            }

            return;
        }

        var completed = item.Status == ProgressStatus.Completed;
        var choice = await page.ShowSheetAsync(
            preview,
            item.Title,
            new DialogButton(completed ? AppResources.ViewArtwork : AppResources.Continue),
            new DialogButton(AppResources.Restart),
            new DialogButton(AppResources.ExportPuzzle),
            new DialogButton(AppResources.Delete, DialogStyle.Danger));
        switch (choice)
        {
            case 0:
                await PlayLauncher.OpenAsync(page, item.PuzzleId);
                break;
            case 1:
                await ConfirmRestartAsync(page, item);
                break;
            case 2:
                await ExportPuzzleAsync(page, item);
                break;
            case 3:
                await ConfirmDeleteAsync(page, item);
                break;
        }
    }

    /// <summary>Shares the puzzle's immutable .goodpixel package (no progress) through the system share sheet.</summary>
    public static async Task ExportPuzzleAsync(AppPage page, LibraryItem item)
    {
        try
        {
            var source = AppServices.Current.Library.PackageFilePath(item.PuzzleId);
            if (source is null)
            {
                page.Toast(AppResources.ActionFailed);
                return;
            }

            // Share a copy under a friendly name; the stored package is never handed out directly.
            var path = System.IO.Path.Combine(FileHelpers.ShareDir, FileHelpers.FileTitle(item.Title, ".goodpixel"));
            await Task.Run(() => File.Copy(source, path, overwrite: true));
            await Share.Default.RequestAsync(new ShareFileRequest(item.Title, new ShareFile(path, FileHelpers.PuzzleMime)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FeatureNotSupportedException)
        {
            page.Toast(AppResources.ActionFailed);
        }
    }

    public static async Task<bool> ConfirmRestartAsync(AppPage page, LibraryItem item)
    {
        if (!await DeleteProtection.AllowAsync(page, Labels.Format(AppResources.RestartActionFormat, item.Title)))
        {
            return false;
        }

        var ok = await page.ShowDialogAsync(
            Icons.Refresh,
            AppResources.RestartTitle,
            Labels.Format(AppResources.RestartMessage, item.Title),
            new DialogButton(AppResources.Cancel, IsCancel: true),
            new DialogButton(AppResources.Restart, DialogStyle.Danger)) == 1;
        if (!ok)
        {
            return false;
        }

        try
        {
            await AppServices.Current.Library.RestartAsync(item.PuzzleId);
            page.Toast(AppResources.RestartDone);
            return true;
        }
        catch (IOException)
        {
            page.Toast(AppResources.ActionFailed);
            return false;
        }
    }

    public static async Task<bool> ConfirmDeleteAsync(AppPage page, LibraryItem item)
    {
        if (!await DeleteProtection.AllowAsync(page, Labels.Format(AppResources.DeleteActionFormat, item.Title)))
        {
            return false;
        }

        var personal = item.Source == PuzzleSource.Personal;
        var ok = await page.ShowDialogAsync(
            Icons.Trash,
            personal ? AppResources.DeleteCreationTitle : AppResources.DeleteArtworkTitle,
            Labels.Format(personal ? AppResources.DeleteCreationMessage : AppResources.DeleteArtworkMessage, item.Title),
            new DialogButton(AppResources.Cancel, IsCancel: true),
            new DialogButton(AppResources.Delete, DialogStyle.Danger)) == 1;
        if (!ok)
        {
            return false;
        }

        try
        {
            await AppServices.Current.Library.DeleteArtworkAsync(item.PuzzleId);
            page.Toast(AppResources.Deleted);
            return true;
        }
        catch (IOException)
        {
            page.Toast(AppResources.ActionFailed);
            return false;
        }
    }
}

using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.App.Views;
using GoodPixel.Core.Library;

namespace GoodPixel.App.Pages;

/// <summary>My Creations: personal (created or imported) puzzles with size, open, share .goodpixel and delete.</summary>
public sealed class CreationsPage : SubPage
{
    private readonly VerticalStackLayout _list = new() { Spacing = Theme.Gap };

    public CreationsPage()
        : base(AppResources.TabSettings)
    {
        Add(Ui.ScreenTitle(AppResources.MyCreations, AppResources.CreationsPageSubtitle, Icons.Image));
        Add(_list);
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
        var items = lib.CreationItems().OrderByDescending(i => i.AddedAt).ToList();
        _list.Clear();
        if (items.Count == 0)
        {
            _list.Add(EmptyState.Create(Icons.Image, AppResources.NoCreationsTitle, AppResources.NoCreationsText, Ui.Primary(AppResources.CreateAPuzzle, async () =>
            {
                await Nav.PopToRootAsync();
                Nav.Find<MainPage>()?.Select(2);
            })));
            return;
        }

        foreach (var item in items)
        {
            var bytes = lib.Find(item.PuzzleId)?.PackageBytes ?? 0;
            var thumb = new Controls.PuzzleThumb { Item = item, WidthRequest = 72, HeightRequest = 72, VerticalOptions = LayoutOptions.Center };
            AutomationProperties.SetIsInAccessibleTree(thumb, false);
            var details = $"{Labels.Bytes(bytes)} • {Labels.Format(AppResources.DimensionsFormat, item.Width, item.Height)} • {Labels.Plural(item.ColorCount, AppResources.ColorsOne, AppResources.ColorsOther)}";
            var texts = new VerticalStackLayout
            {
                Spacing = 3,
                VerticalOptions = LayoutOptions.Center,
                Children = { Ui.Text(item.Title, 17, bold: true), Ui.Text(details, 14, secondary: true), Ui.Text(Labels.Of(item.Status), 14, secondary: true) },
            };
            var more = Ui.CircleButton(Icons.More, $"{AppResources.MoreActions}, {item.Title}", () => ActionsAsync(item), 44);
            var grid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 12, Padding = new Thickness(10) };
            grid.Add(thumb, 0);
            grid.Add(texts, 1);
            grid.Add(more, 2);
            var card = Ui.Card(grid, 0);
            Ui.MakeButton(texts, $"{item.Title}. {details}. {Labels.Of(item.Status)}", () => PlayLauncher.OpenAsync(this, item.PuzzleId));
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => _ = PlayLauncher.OpenAsync(this, item.PuzzleId);
            thumb.GestureRecognizers.Add(tap);
            _list.Add(card);
        }
    }

    private async Task ActionsAsync(LibraryItem item)
    {
        var preview = new Controls.PuzzleThumb { Item = item, HeightRequest = 200, WidthRequest = 200, HorizontalOptions = LayoutOptions.Center };
        AutomationProperties.SetIsInAccessibleTree(preview, false);
        var open = item.Status switch
        {
            ProgressStatus.Completed => AppResources.ViewArtwork,
            ProgressStatus.InProgress => AppResources.Continue,
            _ => AppResources.Play,
        };
        var choice = await ShowSheetAsync(
            preview,
            item.Title,
            new DialogButton(open),
            new DialogButton(AppResources.SharePuzzleFile),
            new DialogButton(AppResources.Delete, DialogStyle.Danger));
        switch (choice)
        {
            case 0:
                await PlayLauncher.OpenAsync(this, item.PuzzleId);
                break;
            case 1:
                await ShareAsync(item);
                break;
            case 2:
                await ArtworkActions.ConfirmDeleteAsync(this, item);
                break;
        }
    }

    private async Task ShareAsync(LibraryItem item)
    {
        try
        {
            var source = AppServices.Current.Library.PackageFilePath(item.PuzzleId);
            if (source is null)
            {
                Toast(AppResources.ActionFailed);
                return;
            }

            // Share a copy under a friendly name; the stored package is never handed out directly.
            var path = Path.Combine(FileHelpers.ShareDir, FileHelpers.FileTitle(item.Title, ".goodpixel"));
            await Task.Run(() => File.Copy(source, path, overwrite: true));
            await Share.Default.RequestAsync(new ShareFileRequest(item.Title, new ShareFile(path, FileHelpers.PuzzleMime)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FeatureNotSupportedException)
        {
            Toast(AppResources.ActionFailed);
        }
    }
}

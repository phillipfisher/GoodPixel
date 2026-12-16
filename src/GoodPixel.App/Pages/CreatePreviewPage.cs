using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Formats;
using GoodPixel.Formats.Packages;
using GoodPixel.Imaging;
using GoodPixel.Storage.Library;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Pages;

/// <summary>
/// Final step: the actual generated puzzle, optional title (prefilled automatic name), and — when reached via
/// Advanced — resolution and colour-count controls whose changes regenerate after a short debounce, cancelling any
/// generation still running. Create Puzzle stores the immutable personal package and opens it for play.
/// </summary>
public sealed class CreatePreviewPage : AppPage
{
    private static readonly int[] Sizes = [16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256];
    private static readonly int[] ColorCounts = [2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 30, 36, 40, 48, 56, 64, 75, 88, 100];

    private readonly CreationSession _session;
    private readonly GeneratedPreview _preview;
    private readonly Entry _title;
    private readonly Label _sizeValue;
    private readonly Label _colorsValue;
    private readonly Button _create;
    private int _size;
    private int _colors;
    private int _generation;
    private bool _creating;

    public CreatePreviewPage(CreationSession session, int size, int colors, bool advanced)
    {
        _session = session;
        _size = CreationPresets.ClampSize(size);
        _colors = CreationPresets.ClampColors(colors);
        _preview = new GeneratedPreview(advanced ? 280 : 300);

        var existing = AppServices.Current.Library.CreationItems().Select(i => i.Title);
        _title = new Entry
        {
            Text = PersonalPuzzleFactory.AutoTitle(DateOnly.FromDateTime(DateTime.Now), existing),
            MaxLength = PersonalPuzzleFactory.MaxTitleLength,
            FontSize = 17,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Done,
            Keyboard = Keyboard.Text,
        }.Themed(Entry.TextColorProperty, Theme.Text).Themed(Entry.PlaceholderColorProperty, Theme.TextSecondary);
        _title.Placeholder = AppResources.TitlePlaceholder;
        SemanticProperties.SetDescription(_title, AppResources.PuzzleTitle);
        var titleCard = Ui.Card(new VerticalStackLayout
        {
            Padding = new Thickness(16, 10, 16, 6),
            Spacing = 0,
            Children = { Ui.Text(AppResources.PuzzleTitle, 14, bold: true, secondary: true), _title },
        });

        _sizeValue = ValueLabel();
        _colorsValue = ValueLabel();
        var column = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(0, 0, 0, 8), MaximumWidthRequest = 520, Children = { _preview } };
        if (advanced)
        {
            column.Add(SettingRow(Icons.Squares, AppResources.Resolution, _sizeValue, PickSizeAsync));
            column.Add(SettingRow(Icons.Palette, AppResources.ColorCount, _colorsValue, PickColorsAsync));
        }

        column.Add(titleCard);
        _create = Ui.Primary(AppResources.CreatePuzzle, CreateAsync);
        _create.MaximumWidthRequest = 520;

        var grid = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            RowSpacing = 12,
            Padding = new Thickness(Theme.PagePadding, 8, Theme.PagePadding, 20),
            MaximumWidthRequest = Theme.MaxContentWidth,
        };
        grid.Add(Ui.Header(AppResources.Tagline, () => Nav.PopAsync()), 0, 0);
        grid.Add(Ui.ScreenTitle(AppResources.PreviewTitle, advanced ? AppResources.PreviewSubtitleAdvanced : AppResources.PreviewSubtitle), 0, 1);
        grid.Add(new ScrollView { Content = column }, 0, 2);
        grid.Add(_create, 0, 3);
        Body = grid;
        UpdateValues();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_preview.Puzzle is null || _preview.Busy)
        {
            _ = RegenerateAsync(TimeSpan.Zero);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _session.Cancel();
    }

    private static Label ValueLabel() => Ui.Text(string.Empty, 16, bold: true);

    private static Border SettingRow(string icon, string label, Label value, Func<Task> onTap)
    {
        value.VerticalOptions = LayoutOptions.Center;
        var pill = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            StrokeThickness = 1,
            Padding = new Thickness(14, 8),
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout { Spacing = 8, Children = { value, new IconView(Icons.ChevronDown, 18) { VerticalOptions = LayoutOptions.Center } } },
        }.Themed(Border.StrokeProperty, Theme.Divider).Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 14, Padding = new Thickness(14, 10) };
        grid.Add(new IconView(icon, 28) { VerticalOptions = LayoutOptions.Center }.Themed(IconView.ColorProperty, Theme.Accent), 0);
        grid.Add(new Label { Text = label, FontSize = 17, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }.Themed(Label.TextColorProperty, Theme.Text), 1);
        grid.Add(pill, 2);
        var card = Ui.Card(grid, 0);
        Ui.MakeButton(card, label, onTap);
        value.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == Label.TextProperty.PropertyName)
            {
                SemanticProperties.SetDescription(card, $"{label}: {value.Text}");
            }
        };
        return card;
    }

    private void UpdateValues()
    {
        _sizeValue.Text = Labels.Format(AppResources.SizeFormat, _size);
        _colorsValue.Text = Labels.Plural(_colors, AppResources.ColorsOne, AppResources.ColorsOther);
    }

    private async Task PickSizeAsync()
    {
        var choice = await ShowChoiceAsync(AppResources.Resolution, Sizes.Select(s => Labels.Format(AppResources.SizeFormat, s)).ToArray(), Array.IndexOf(Sizes, _size));
        if (choice >= 0 && Sizes[choice] != _size)
        {
            _size = Sizes[choice];
            UpdateValues();
            await RegenerateAsync(TimeSpan.FromMilliseconds(250));
        }
    }

    private async Task PickColorsAsync()
    {
        var choice = await ShowChoiceAsync(AppResources.ColorCount, ColorCounts.Select(c => Labels.Plural(c, AppResources.ColorsOne, AppResources.ColorsOther)).ToArray(), Array.IndexOf(ColorCounts, _colors));
        if (choice >= 0 && ColorCounts[choice] != _colors)
        {
            _colors = ColorCounts[choice];
            UpdateValues();
            await RegenerateAsync(TimeSpan.FromMilliseconds(250));
        }
    }

    private async Task<GeneratedPuzzle?> RegenerateAsync(TimeSpan debounce)
    {
        var generation = ++_generation;
        _preview.Busy = true;
        _create.IsEnabled = false;
        var result = await _session.GenerateAsync(_size, _colors, debounce);
        if (generation != _generation)
        {
            return null;
        }

        if (result is not null)
        {
            _preview.Puzzle = result;
            _create.IsEnabled = true;
        }

        return result;
    }

    private async Task CreateAsync()
    {
        if (_creating)
        {
            return;
        }

        _creating = true;
        _create.IsEnabled = false;
        try
        {
            var puzzle = _session.TryGetCached(_size, _colors) ?? await RegenerateAsync(TimeSpan.Zero);
            if (puzzle is null)
            {
                return;
            }

            var lib = AppServices.Current.Library;
            var title = PersonalPuzzleFactory.ResolveTitle(_title.Text, DateOnly.FromDateTime(DateTime.Now), lib.CreationItems().Select(i => i.Title));
            var id = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var package = await Task.Run(() => PuzzlePackageReader.Read(PersonalPuzzleFactory.CreatePackage(puzzle, title, id, now)));
            var result = await lib.AddPersonalAsync(package);
            if (result.Status != ImportStatus.Added)
            {
                await AlertAsync(Icons.Warning, AppResources.CreateFailedTitle, AppResources.CreateFailedMessage);
                return;
            }

            await Nav.PopToRootAsync();
            if (Nav.Find<MainPage>() is { } main)
            {
                main.Select(1);
                await PlayLauncher.OpenAsync(main, id);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatValidationException or InvalidOperationException)
        {
            await AlertAsync(Icons.Warning, AppResources.CreateFailedTitle, AppResources.CreateFailedMessage);
        }
        finally
        {
            _creating = false;
            _create.IsEnabled = _preview.Puzzle is not null;
        }
    }
}

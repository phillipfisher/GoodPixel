using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.Imaging;
using Microsoft.Maui.Controls.Shapes;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Pages;

/// <summary>
/// Five simple presets with the real generated result previewed above them, an Advanced link for custom
/// resolution/colours, and Next to name and create the puzzle.
/// </summary>
public sealed class CreateDifficultyPage : AppPage
{
    private readonly CreationSession _session;
    private readonly GeneratedPreview _preview;
    private readonly VerticalStackLayout _rows = new() { Spacing = 10 };
    private CreationPreset _selected = CreationPresets.All[2];

    public CreateDifficultyPage(CreationSession session)
    {
        _session = session;
        _preview = new GeneratedPreview(220);
        var advanced = new Label { Text = AppResources.Advanced, FontSize = 17, FontAttributes = FontAttributes.Bold, TextDecorations = TextDecorations.Underline, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(8, 12) }
            .Themed(Label.TextColorProperty, Theme.Accent);
        Ui.MakeButton(advanced, AppResources.Advanced, () => Nav.PushAsync(new CreatePreviewPage(_session, _selected.Size, _selected.Colors, advanced: true)));
        var next = Ui.Primary(AppResources.Next, () => Nav.PushAsync(new CreatePreviewPage(_session, _selected.Size, _selected.Colors, advanced: false)));
        var bottom = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 16, MaximumWidthRequest = 520 };
        bottom.Add(advanced, 0);
        bottom.Add(next, 1);

        var column = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(0, 0, 0, 8), MaximumWidthRequest = 520, Children = { _preview, _rows } };
        var grid = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            RowSpacing = 12,
            Padding = new Thickness(Theme.PagePadding, 8, Theme.PagePadding, 20),
            MaximumWidthRequest = Theme.MaxContentWidth,
        };
        grid.Add(Ui.Header(AppResources.Tagline, () => Nav.PopAsync()), 0, 0);
        grid.Add(Ui.ScreenTitle(AppResources.ChooseDifficultyTitle, AppResources.ChooseDifficultySubtitle), 0, 1);
        grid.Add(new ScrollView { Content = column }, 0, 2);
        grid.Add(bottom, 0, 3);
        Body = grid;
        BuildRows();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _session.Cancel();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_preview.Puzzle is null || _preview.Busy)
        {
            _ = UpdatePreviewAsync();
        }
    }

    private void BuildRows()
    {
        _rows.Clear();
        for (var i = 0; i < CreationPresets.All.Count; i++)
        {
            var preset = CreationPresets.All[i];
            _rows.Add(PresetRow(preset, i + 2, preset == _selected, () =>
            {
                _selected = preset;
                BuildRows();
                _ = UpdatePreviewAsync();
                return Task.CompletedTask;
            }));
        }
    }

    private async Task UpdatePreviewAsync()
    {
        var preset = _selected;
        _preview.Busy = true;
        var result = await _session.GenerateAsync(preset.Size, preset.Colors);
        if (result is not null && preset == _selected)
        {
            _preview.Puzzle = result;
        }
    }

    private static Border PresetRow(CreationPreset preset, int density, bool selected, Func<Task> onTap)
    {
        var name = Ui.Text(Labels.Of(preset.Difficulty), 17, bold: true);
        var detail = Ui.Text(Labels.Format(AppResources.PresetDetailFormat, preset.Size, preset.Colors), 14, secondary: true);
        var texts = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { name, detail } };
        var radio = new Border
        {
            WidthRequest = 26,
            HeightRequest = 26,
            StrokeShape = new Ellipse(),
            StrokeThickness = 2,
            VerticalOptions = LayoutOptions.Center,
            Padding = 5,
            Content = selected ? new Border { StrokeThickness = 0, StrokeShape = new Ellipse() }.Themed(VisualElement.BackgroundColorProperty, Theme.Accent) : null,
        }.Themed(Border.StrokeProperty, selected ? Theme.Accent : Theme.TextSecondary);
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 14, Padding = new Thickness(14, 10) };
        grid.Add(new DensityIcon(density) { WidthRequest = 34, HeightRequest = 34, VerticalOptions = LayoutOptions.Center }, 0);
        grid.Add(texts, 1);
        grid.Add(radio, 2);
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            StrokeThickness = 2,
            Content = grid,
            MinimumHeightRequest = Theme.MinTouch + 8,
        }.Themed(VisualElement.BackgroundColorProperty, selected ? Theme.AccentSoft : Theme.Surface).Themed(Border.StrokeProperty, selected ? Theme.Accent : Theme.Surface);
        var label = Labels.Format(AppResources.PresetA11yFormat, Labels.Of(preset.Difficulty), preset.Size, preset.Colors);
        Ui.MakeButton(card, selected ? Labels.Format(AppResources.A11ySelected, label) : label, onTap);
        return card;
    }

    /// <summary>Small square of n×n cells hinting at the detail level.</summary>
    private sealed class DensityIcon : SKCanvasView
    {
        private readonly int _n;

        public DensityIcon(int n)
        {
            _n = n;
            InputTransparent = true;
            AutomationProperties.SetIsInAccessibleTree(this, false);
            PaintSurface += (_, e) =>
            {
                var c = e.Surface.Canvas;
                c.Clear(SKColors.Transparent);
                var size = Math.Min(e.Info.Width, e.Info.Height);
                var gap = Math.Max(1f, size * 0.06f / (_n / 2f));
                var cell = (size - (gap * (_n - 1))) / _n;
                using var paint = new SKPaint { IsAntialias = true };
                var accent = Theme.Resolve(Theme.Accent).ToSKColor();
                for (var y = 0; y < _n; y++)
                {
                    for (var x = 0; x < _n; x++)
                    {
                        paint.Color = accent.WithAlpha((byte)((x + y) % 3 == 0 ? 255 : 150));
                        c.DrawRoundRect(SKRect.Create(x * (cell + gap), y * (cell + gap), cell, cell), cell * 0.2f, cell * 0.2f, paint);
                    }
                }
            };
        }
    }
}

/// <summary>Square framed preview of a generated puzzle with its actual size, colour count and difficulty.</summary>
public sealed class GeneratedPreview : VerticalStackLayout
{
    private readonly ArtView _art = new();
    private readonly ActivityIndicator _spinner = new() { WidthRequest = 40, HeightRequest = 40, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Label _caption;
    private GeneratedPuzzle? _puzzle;

    public GeneratedPreview(double size)
    {
        Spacing = 10;
        _spinner.Themed(ActivityIndicator.ColorProperty, Theme.Accent);
        var frame = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = 5,
            WidthRequest = size,
            HeightRequest = size,
            HorizontalOptions = LayoutOptions.Center,
            Content = new Grid { Children = { _art, _spinner } },
            Shadow = new Shadow { Radius = 14, Opacity = 0.18f, Offset = new Point(0, 4), Brush = new SolidColorBrush(Color.FromArgb("#5A3FB0")) },
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        _caption = Ui.Text(" ", 15, bold: true, secondary: true, align: TextAlignment.Center);
        Add(frame);
        Add(_caption);
        ArtFrame = frame;
    }

    public Border ArtFrame { get; }

    public bool Busy
    {
        get => _spinner.IsRunning;
        set
        {
            _spinner.IsRunning = value;
            _spinner.IsVisible = value;
            _art.Opacity = value ? 0.45 : 1;
            if (value)
            {
                _caption.Text = AppResources.Generating;
            }
        }
    }

    public GeneratedPuzzle? Puzzle
    {
        get => _puzzle;
        set
        {
            _puzzle = value;
            _art.Image = value?.Image;
            Busy = false;
            _caption.Text = value is null ? " " : Labels.Format(AppResources.GeneratedFormat, value.Width, value.Height, value.ActualColors, Labels.Of(value.Difficulty));
            SemanticProperties.SetDescription(_art, value is null ? AppResources.Generating : Labels.Format(AppResources.A11yGeneratedPreview, _caption.Text));
        }
    }
}

using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Core;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Controls;

/// <summary>
/// Paged palette. Page 0 is Quick Settings (Sound / Haptics / Smart Fill); pages 1..N hold color tiles with a
/// per-color inset progress bar. The small gear sits immediately left of the page dots. Swipe to change page.
/// </summary>
public sealed class PalettePanel : ContentView
{
    private readonly PaintBoard _board;
    private readonly Grid _page = new();
    private readonly HorizontalStackLayout _nav = new() { Spacing = 4, HorizontalOptions = LayoutOptions.Center };
    private readonly Dictionary<int, (Border Tile, BoxView Fill, Grid Track, View Number, View Check)> _tiles = [];
    private PaletteLayout _layout;
    private int _current = 1;
    private int _selected;
    private bool _sideMode;
    private double _tileWidth = 60;

    public PalettePanel(PaintBoard board, int selected)
    {
        _board = board;
        _selected = selected;
        _layout = PaletteLayout.Portrait(board.Puzzle.Palette.Count);
        _current = _layout.PageForColor(selected);
        var stack = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(12, 14, 12, 8), Children = { _page, _nav } };
        var card = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(26) },
            Content = stack,
            Shadow = new Shadow { Radius = 16, Opacity = 0.16f, Offset = new Point(0, -2), Brush = new SolidColorBrush(Color.FromArgb("#5A3FB0")) },
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        Content = card;
        var left = new SwipeGestureRecognizer { Direction = SwipeDirection.Left };
        left.Swiped += (_, _) => ShowPage(Math.Min(_layout.TotalPages - 1, _current + 1));
        var right = new SwipeGestureRecognizer { Direction = SwipeDirection.Right };
        right.Swiped += (_, _) => ShowPage(Math.Max(0, _current - 1));
        card.GestureRecognizers.Add(left);
        card.GestureRecognizers.Add(right);
        Build();
    }

    public event Action<int>? ColorSelected;

    public event Action? SmartFillChanged;

    public int Selected => _selected;

    /// <summary>Lays out for a bottom bar (portrait phone) or a side panel with the given size.</summary>
    public void Configure(bool side, double width, double height)
    {
        var count = _board.Puzzle.Palette.Count;
        var tile = side ? 84.0 : 0;
        var layout = side ? PaletteLayout.Fit(count, width - 24, Math.Max(200, height - 90), tile, portraitPhone: false) : PaletteLayout.Portrait(count);
        var tileWidth = Math.Max(44, ((width - 24) / layout.Columns) - 8);
        if (layout.Columns == _layout.Columns && layout.Rows == _layout.Rows && side == _sideMode && Math.Abs(tileWidth - _tileWidth) < 1)
        {
            return;
        }

        var wasSettings = _current == 0;
        _layout = layout;
        _sideMode = side;
        _tileWidth = tileWidth;
        _current = wasSettings ? 0 : _layout.PageForColor(_selected);
        Build();
    }

    public void Select(int index)
    {
        if (index == _selected)
        {
            return;
        }

        var old = _selected;
        _selected = index;
        UpdateTile(old);
        UpdateTile(index);
    }

    /// <summary>Refreshes progress bars for the given palette indexes (after painting).</summary>
    public void UpdateProgress(IEnumerable<int> colors)
    {
        foreach (var c in colors)
        {
            UpdateTile(c);
        }
    }

    private void ShowPage(int page)
    {
        if (page == _current)
        {
            return;
        }

        _current = page;
        Build();
        SemanticScreenReader.Default.Announce(page == 0 ? AppResources.QuickSettings : Labels.Format(AppResources.A11yPaletteOfPages, page, _layout.ColorPageCount));
    }

    private void Build()
    {
        _page.Clear();
        _page.RowDefinitions.Clear();
        _page.ColumnDefinitions.Clear();
        _tiles.Clear();
        if (_current == 0)
        {
            BuildSettings();
        }
        else
        {
            BuildColors();
        }

        BuildNav();
    }

    private void BuildColors()
    {
        _page.ColumnSpacing = 8;
        _page.RowSpacing = 8;
        for (var c = 0; c < _layout.Columns; c++)
        {
            _page.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        var tileHeight = Math.Clamp(_tileWidth * 0.74, 48, 84);
        for (var r = 0; r < _layout.Rows; r++)
        {
            _page.RowDefinitions.Add(new RowDefinition(tileHeight));
        }

        var i = 0;
        foreach (var color in _layout.ColorsOnPage(_current))
        {
            var tile = MakeTile(color, tileHeight);
            _page.Add(tile, i % _layout.Columns, i / _layout.Columns);
            i++;
        }
    }

    private Border MakeTile(int index, double height)
    {
        var rgb = _board.Puzzle.Palette[index];
        var bg = Color.FromRgb(rgb.R, rgb.G, rgb.B);
        var textRgb = rgb.ContrastingText();
        var fg = Color.FromRgb(textRgb.R, textRgb.G, textRgb.B);
        var number = new Label
        {
            Text = (index + 1).ToString(System.Globalization.CultureInfo.CurrentCulture),
            FontSize = Math.Clamp(height * 0.36, 16, 28),
            FontAttributes = FontAttributes.Bold,
            TextColor = fg,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        var check = new IconView(Icons.Check, Math.Clamp(height * 0.42, 18, 30)) { Color = fg, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, IsVisible = false };
        var fill = new BoxView { CornerRadius = 4, HorizontalOptions = LayoutOptions.Start, Color = Color.FromArgb("#2BC84A") };
        var track = new Grid { HeightRequest = 8, Margin = new Thickness(8, 0, 8, 7), VerticalOptions = LayoutOptions.End, Children = { new BoxView { CornerRadius = 4, Color = Color.FromRgba(255, 255, 255, 0.75) }, fill } };
        var inner = new Grid { Children = { number, check, track } };
        number.Margin = new Thickness(0, 0, 0, 10);
        check.Margin = new Thickness(0, 0, 0, 10);
        var tile = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = bg,
            Content = inner,
            Padding = 0,
        };
        track.SizeChanged += (_, _) => SetFill(index);
        Ui.MakeButton(tile, string.Empty, () =>
        {
            Select(index);
            ColorSelected?.Invoke(index);
            return Task.CompletedTask;
        });
        _tiles[index] = (tile, fill, track, number, check);
        UpdateTile(index);
        return tile;
    }

    private void SetFill(int index)
    {
        if (!_tiles.TryGetValue(index, out var t) || t.Track.Width <= 0)
        {
            return;
        }

        var total = _board.Puzzle.TotalForColor(index);
        var done = _board.CorrectForColor(index);
        var frac = total == 0 ? 1 : (double)done / total;
        t.Track.Opacity = done > 0 ? 1 : 0;
        t.Fill.WidthRequest = Math.Max(done > 0 ? 6 : 0, t.Track.Width * frac);
    }

    private void UpdateTile(int index)
    {
        if (!_tiles.TryGetValue(index, out var t))
        {
            return;
        }

        var selected = index == _selected;
        var complete = _board.IsColorComplete(index);
        t.Tile.StrokeThickness = selected ? 4 : 0;
        t.Tile.Themed(Border.StrokeProperty, Theme.Accent);
        t.Tile.Scale = selected ? 1.0 : 0.96;
        t.Number.IsVisible = !complete;
        t.Check.IsVisible = complete;
        SetFill(index);
        var total = _board.Puzzle.TotalForColor(index);
        var done = _board.CorrectForColor(index);
        var desc = complete ? Labels.Format(AppResources.A11yColorComplete, index + 1) : Labels.Format(AppResources.A11yColorProgress, index + 1, done, total);
        SemanticProperties.SetDescription(t.Tile, selected ? Labels.Format(AppResources.A11ySelected, desc) : desc);
    }

    private void BuildSettings()
    {
        var s = AppServices.Current.Settings.Current;
        _page.ColumnSpacing = 10;
        _page.RowSpacing = 10;
        var items = new (string Icon, string Label, bool Value, Action<bool> Set)[]
        {
            (Icons.Sound, AppResources.Sound, s.SoundEnabled, v => AppServices.Current.Settings.Update(x => x with { SoundEnabled = v })),
            (Icons.Haptics, AppResources.Haptics, s.HapticsEnabled, v => AppServices.Current.Settings.Update(x => x with { HapticsEnabled = v })),
            (Icons.Sparkles, AppResources.SmartFill, s.SmartFill, v =>
            {
                AppServices.Current.Settings.Update(x => x with { SmartFill = v });
                SmartFillChanged?.Invoke();
            }),
        };
        var columns = _sideMode ? 1 : 3;
        for (var c = 0; c < columns; c++)
        {
            _page.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        for (var i = 0; i < items.Length; i++)
        {
            var it = items[i];
            var sw = new Switch { IsToggled = it.Value, HorizontalOptions = LayoutOptions.Center }.Themed(Switch.OnColorProperty, Theme.Accent);
            SemanticProperties.SetDescription(sw, it.Label);
            sw.Toggled += (_, e) => it.Set(e.Value);
            var label = Ui.Text(it.Label, 16, bold: true, align: TextAlignment.Center);
            label.MaxLines = 1;
            label.LineBreakMode = LineBreakMode.TailTruncation;
            var icon = new IconView(it.Icon, 30) { HorizontalOptions = LayoutOptions.Center };
            View content = _sideMode
                ? new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8, Children = { icon, label, sw } }
                : new VerticalStackLayout { Spacing = 6, Children = { icon, label, sw } };
            if (content is Grid g)
            {
                Grid.SetColumn(label, 1);
                Grid.SetColumn(sw, 2);
                label.HorizontalTextAlignment = TextAlignment.Start;
                label.VerticalOptions = LayoutOptions.Center;
                icon.VerticalOptions = LayoutOptions.Center;
            }

            var card = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 18 },
                Padding = new Thickness(8, 12),
                Content = content,
            }.Themed(VisualElement.BackgroundColorProperty, Theme.SurfaceAlt);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => sw.IsToggled = !sw.IsToggled;
            card.GestureRecognizers.Add(tap);
            if (_sideMode)
            {
                _page.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                _page.Add(card, 0, i);
            }
            else
            {
                _page.Add(card, i, 0);
            }
        }
    }

    private void BuildNav()
    {
        _nav.Clear();
        var onSettings = _current == 0;
        var gear = new IconView(Icons.Gear, 26) { VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
        gear.Themed(IconView.ColorProperty, onSettings ? Theme.Accent : Theme.Text);
        var gearHost = new Border
        {
            WidthRequest = Theme.MinTouch,
            HeightRequest = Theme.MinTouch,
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            Content = gear,
        }.Themed(VisualElement.BackgroundColorProperty, onSettings ? Theme.AccentSoft : Theme.Surface);
        Ui.MakeButton(gearHost, onSettings ? Labels.Format(AppResources.A11ySelected, AppResources.QuickSettings) : AppResources.QuickSettings, () =>
        {
            ShowPage(onSettings ? _layout.PageForColor(_selected) : 0);
            return Task.CompletedTask;
        });
        _nav.Add(gearHost);
        if (_layout.ColorPageCount <= 1 && !onSettings)
        {
            return;
        }

        for (var p = 1; p <= _layout.ColorPageCount; p++)
        {
            var page = p;
            var on = p == _current;
            var dot = new BoxView { WidthRequest = 12, HeightRequest = 12, CornerRadius = 6, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, InputTransparent = true }
                .Themed(BoxView.ColorProperty, on ? Theme.Accent : Theme.Divider);
            var hit = new Grid { WidthRequest = 28, HeightRequest = Theme.MinTouch, Children = { dot } };
            var desc = Labels.Format(AppResources.A11yPaletteOfPages, page, _layout.ColorPageCount);
            Ui.MakeButton(hit, on ? Labels.Format(AppResources.A11ySelected, desc) : desc, () =>
            {
                ShowPage(page);
                return Task.CompletedTask;
            });
            _nav.Add(hit);
        }
    }
}

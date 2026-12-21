using System.Diagnostics;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Core;
using GoodPixel.Core.Input;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Controls;

/// <summary>
/// Paged palette. Page 0 is Quick Settings (Sound / Haptics / Smart Fill); pages 1..N hold color tiles with a
/// per-color inset progress bar. The small gear sits immediately left of the page dots. Pages scroll with the
/// finger and snap one page at a time (native paging: UICollectionView on iOS, RecyclerView snap on Android; on
/// Windows a left-button mouse drag also pages, see PalettePagerMouse).
/// </summary>
public sealed class PalettePanel : ContentView
{
    private const double PageSpacing = 8;

    /// <summary>Outer top/bottom margin of the side panel (the play page applies it).</summary>
    public const double SideMargin = 12;

    // Three stacked setting cards (padding + switch, which is tallest on WinUI) with 10 spacing.
    private const double SideSettingsHeight = (3 * 68) + (2 * 10);
    private double _sidePager;
    private readonly PaintBoard _board;
    private CarouselView _pager = null!;
    private readonly VerticalStackLayout _stack = new() { Spacing = 8, Padding = new Thickness(12, 14, 12, 8) };
    private readonly HorizontalStackLayout _nav = new() { Spacing = 4, HorizontalOptions = LayoutOptions.Center };
    private readonly TapCounter _findTaps = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<int, (Border Tile, ColorProgressBar Track, View Number, View Check)> _tiles = [];
    private PaletteLayout _layout;
    private int _current = 1;
    private int _selected;
    private bool _sideMode;
    private double _tileWidth = 60;
    private bool _rebuilding;
    private int _generation;
    private bool _mouseSwiping;
    private TimeSpan _swipeQuietUntil;

    public PalettePanel(PaintBoard board, int selected)
    {
        _board = board;
        _selected = selected;
        _layout = PaletteLayout.Portrait(board.Puzzle.Palette.Count);
        _current = _layout.PageForColor(selected);
        _stack.Children.Add(_nav);
        var card = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(26) },
            Content = _stack,
            Shadow = new Shadow { Radius = 16, Opacity = 0.16f, Offset = new Point(0, -2), Brush = new SolidColorBrush(Color.FromArgb("#5A3FB0")) },
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        Content = card;
        Rebuild();
    }

    public event Action<int>? ColorSelected;

    /// <summary>Raised on a quick triple tap of a colour tile: find an unsolved pixel of that colour.</summary>
    public event Action<int>? ColorFindRequested;

    public event Action? SmartFillChanged;

    public int Selected => _selected;

    private double TileHeight => Math.Clamp(_tileWidth * 0.74, 48, 84);

    /// <summary>True while a mouse drag is paging the carousel, and briefly after, so its release isn't also a tap.</summary>
    private bool SwipeSuppressesTap => _mouseSwiping || _clock.Elapsed < _swipeQuietUntil;

    private void OnMouseSwipe(bool active)
    {
        _mouseSwiping = active;
        if (!active)
        {
            _swipeQuietUntil = _clock.Elapsed + TimeSpan.FromMilliseconds(300);
        }
    }

    /// <summary>Lays out for a bottom bar (portrait phone) or a side panel with the given size.</summary>
    public void Configure(bool side, double width, double height)
    {
        var count = _board.Puzzle.Palette.Count;
        var tile = side ? 84.0 : 0;

        // A side panel fills the available height: page area = height - outer margins - padding - spacing - page dots.
        var sidePager = side ? Math.Max(SideSettingsHeight, height - SideMargin * 2 - 22 - 8 - Theme.MinTouch) : 0;
        var layout = side ? PaletteLayout.Fit(count, width - 24, sidePager, tile, portraitPhone: false) : PaletteLayout.Portrait(count);
        var tileWidth = Math.Max(44, ((width - 24) / layout.Columns) - 8);
        if (layout.Columns == _layout.Columns && layout.Rows == _layout.Rows && side == _sideMode && Math.Abs(tileWidth - _tileWidth) < 1)
        {
            if (side && Math.Abs(sidePager - _sidePager) >= 1)
            {
                _sidePager = sidePager;
                _pager.HeightRequest = sidePager;
            }

            return;
        }

        var wasSettings = _current == 0;
        _layout = layout;
        _sideMode = side;
        _sidePager = sidePager;
        _tileWidth = tileWidth;
        _current = wasSettings ? 0 : _layout.PageForColor(_selected);
        Rebuild();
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

        _pager.ScrollTo(page, position: ScrollToPosition.Center, animate: true);
    }

    private void OnPageSettled(int page)
    {
        if (_rebuilding || page < 0 || page >= _layout.TotalPages || page == _current)
        {
            return;
        }

        _current = page;
        BuildNav();
        SemanticScreenReader.Default.Announce(page == 0 ? AppResources.QuickSettings : Labels.Format(AppResources.A11yPaletteOfPages, page, _layout.ColorPageCount));
    }

    private void Rebuild()
    {
        // iOS UICollectionView can retain cells and their old measured sizes when
        // the pager's item count changes during rotation. Replace the native
        // carousel, not just its integer ItemsSource, whenever geometry changes.
        // The puzzle model, selected color and progress are not recreated.
        _rebuilding = true;
        var generation = ++_generation;
        if (_pager is not null)
        {
            _stack.Children.Remove(_pager);
        }

        _tiles.Clear();
        var colorsHeight = (_layout.Rows * TileHeight) + ((_layout.Rows - 1) * PageSpacing);
        var settingsHeight = _sideMode ? SideSettingsHeight : 136;
        var pager = new CarouselView
        {
            Loop = false,
            IsBounceEnabled = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepItemsInView,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal)
            {
                SnapPointsType = SnapPointsType.MandatorySingle,
                SnapPointsAlignment = SnapPointsAlignment.Center,
                ItemSpacing = 0,
            },
            HeightRequest = _sideMode ? Math.Max(_sidePager, settingsHeight) : Math.Max(colorsHeight, settingsHeight),
            ItemTemplate = new DataTemplate(() => new PageHost(this, generation)),
        };
        _pager = pager;
        pager.PositionChanged += (_, e) =>
        {
            if (generation == _generation)
            {
                OnPageSettled(e.CurrentPosition);
            }
        };
        pager.Loaded += (_, _) =>
        {
            if (generation == _generation)
            {
                // Restore the intended page on the new native collection.
                pager.ScrollTo(_current, position: ScrollToPosition.Center, animate: false);
            }
        };
#if ANDROID
        pager.HandlerChanged += (_, _) =>
        {
            if (pager.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
            {
                rv.AddOnScrollListener(new SettleToNearestPage());
            }
        };
#endif
#if WINDOWS
        PalettePagerMouse.Attach(pager, () => _layout.TotalPages, OnMouseSwipe);
#endif
        pager.ItemsSource = Enumerable.Range(0, _layout.TotalPages).ToList();
        pager.Position = _current;
        _stack.Children.Insert(0, pager);
        BuildNav();
        Dispatcher.Dispatch(() =>
        {
            if (generation != _generation)
            {
                return;
            }

            if (pager.IsLoaded)
            {
                pager.ScrollTo(_current, position: ScrollToPosition.Center, animate: false);
            }

            _rebuilding = false;
        });
    }

    private Grid BuildPage(int page) => page == 0 ? BuildSettings() : BuildColors(page);

    private Grid BuildColors(int page)
    {
        var grid = new Grid { ColumnSpacing = PageSpacing, RowSpacing = PageSpacing };
        for (var c = 0; c < _layout.Columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        var tileHeight = TileHeight;
        for (var r = 0; r < _layout.Rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        }

        var i = 0;
        foreach (var color in _layout.ColorsOnPage(page))
        {
            grid.Add(MakeTile(color, tileHeight), i % _layout.Columns, i / _layout.Columns);
            i++;
        }

        return grid;
    }

    /// <summary>Carousel cell; (re)builds its page whenever the platform binds it to a page index.</summary>
    private sealed class PageHost : ContentView
    {
        private readonly PalettePanel _owner;

        private readonly int _generation;

        public PageHost(PalettePanel owner, int generation)
        {
            _owner = owner;
            _generation = generation;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            Content = _generation == _owner._generation && BindingContext is int page
                ? _owner.BuildPage(page) : null;
        }

        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);

            // Pages share one fixed height; grow it if a page needs more (e.g. large accessibility text).
            if (_generation == _owner._generation && width > 0 && Content is { } content)
            {
                var needed = content.Measure(width, double.PositiveInfinity).Height;
                if (needed > _owner._pager.HeightRequest + 0.5)
                {
                    _owner._pager.HeightRequest = Math.Ceiling(needed);
                }
            }
        }
    }

#if ANDROID
    /// <summary>
    /// MAUI's Android carousel only snaps after a fling; a slow drag released between pages would stay there.
    /// When scrolling stops off a page boundary, glide to the nearest page (iOS paging already does this).
    /// </summary>
    private sealed class SettleToNearestPage : AndroidX.RecyclerView.Widget.RecyclerView.OnScrollListener
    {
        public override void OnScrollStateChanged(AndroidX.RecyclerView.Widget.RecyclerView recyclerView, int newState)
        {
            base.OnScrollStateChanged(recyclerView, newState);
            if (newState != AndroidX.RecyclerView.Widget.RecyclerView.ScrollStateIdle)
            {
                return;
            }

            int? nearest = null;
            for (var i = 0; i < recyclerView.ChildCount; i++)
            {
                var dx = recyclerView.GetChildAt(i)!.Left - recyclerView.PaddingLeft;
                if (nearest is null || Math.Abs(dx) < Math.Abs(nearest.Value))
                {
                    nearest = dx;
                }
            }

            if (nearest is { } d && Math.Abs(d) > 1)
            {
                recyclerView.SmoothScrollBy(d, 0);
            }
        }
    }
#endif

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
        var track = new ColorProgressBar { HeightRequest = 8, Margin = new Thickness(8, 0, 8, 7), VerticalOptions = LayoutOptions.End };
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
        Ui.MakeButton(tile, string.Empty, () =>
        {
            if (SwipeSuppressesTap)
            {
                return Task.CompletedTask;
            }

            Select(index);
            ColorSelected?.Invoke(index);
            return Task.CompletedTask;
        });

        // Counted separately: MakeButton ignores taps while its press animation runs.
        var finder = new TapGestureRecognizer();
        finder.Tapped += (_, _) =>
        {
            if (!SwipeSuppressesTap && _findTaps.Register(index, _clock.Elapsed))
            {
                Select(index);
                ColorFindRequested?.Invoke(index);
            }
        };
        tile.GestureRecognizers.Add(finder);
        _tiles[index] = (tile, track, number, check);
        UpdateTile(index);
        return tile;
    }

    private void SetFill(int index)
    {
        if (!_tiles.TryGetValue(index, out var t))
        {
            return;
        }

        var total = _board.Puzzle.TotalForColor(index);
        var done = _board.CorrectForColor(index);
        t.Track.SetProgress(done, total);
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

    private Grid BuildSettings()
    {
        var s = AppServices.Current.Settings.Current;
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10, VerticalOptions = LayoutOptions.Start };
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
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        for (var i = 0; i < items.Length; i++)
        {
            var it = items[i];
            var sw = Ui.Toggle(it.Value);
            sw.HorizontalOptions = LayoutOptions.Center;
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
            tap.Tapped += (_, _) =>
            {
                if (!SwipeSuppressesTap)
                {
                    sw.IsToggled = !sw.IsToggled;
                }
            };
            card.GestureRecognizers.Add(tap);
            if (_sideMode)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                grid.Add(card, 0, i);
            }
            else
            {
                grid.Add(card, i, 0);
            }
        }

        return grid;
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

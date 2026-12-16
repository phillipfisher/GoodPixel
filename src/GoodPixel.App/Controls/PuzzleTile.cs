using GoodPixel.App.Infrastructure;
using GoodPixel.Core.Library;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Controls;

/// <summary>
/// Library card: square thumbnail, title, category and difficulty dots; the My Artwork style instead shows the
/// actual percent and a thin progress bar for in-progress art. Built for CollectionView recycling.
/// </summary>
public sealed class PuzzleTile : ContentView
{
    private readonly PuzzleThumb _thumb = new();
    private readonly Label _title;
    private readonly Label _category;
    private readonly DifficultyDots _dots = new(Core.Difficulty.Beginner);
    private readonly Border _card;
    private readonly Func<bool> _suppressTap;
    private readonly bool _artwork;
    private readonly Label? _percent;
    private readonly Grid? _bar;
    private readonly BoxView? _barFill;

    public PuzzleTile(Func<LibraryItem, Task> onTap, Func<LibraryItem, Task>? onLongPress = null, Func<LibraryItem, Task>? onMore = null, bool artworkStyle = false)
    {
        _artwork = artworkStyle;
        _thumb.ShowPercent = !artworkStyle;
        _title = Ui.Text(string.Empty, 15, bold: true);
        _title.LineBreakMode = LineBreakMode.TailTruncation;
        _title.MaxLines = 1;
        _category = Ui.Text(string.Empty, 13, secondary: true);
        _category.LineBreakMode = LineBreakMode.TailTruncation;
        _category.MaxLines = 1;
        _dots.VerticalOptions = LayoutOptions.Center;
        var meta = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 6, RowSpacing = 4 };
        meta.Add(_category, 0);
        meta.Add(_dots, 1);
        var texts = new VerticalStackLayout { Spacing = 2, Padding = new Thickness(10, 8, 10, 10) };
        if (artworkStyle)
        {
            _percent = Ui.Text(string.Empty, 14, bold: true, secondary: true);
            _percent.VerticalOptions = LayoutOptions.Center;
            var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 6 };
            head.Add(_title, 0);
            head.Add(_percent, 1);
            _barFill = new BoxView { CornerRadius = 3, HorizontalOptions = LayoutOptions.Start }.Themed(BoxView.ColorProperty, Theme.Accent);
            _bar = new Grid { HeightRequest = 6, Margin = new Thickness(0, 6, 0, 2), Children = { new BoxView { CornerRadius = 3 }.Themed(BoxView.ColorProperty, Theme.AccentSoft), _barFill } };
            _bar.SizeChanged += (_, _) => UpdateBar();
            texts.Add(head);
            texts.Add(_bar);
        }
        else
        {
            texts.Add(_title);
            texts.Add(meta);
        }

        // Narrow (3+ column phone) tiles stack the dots under the category instead of squeezing it.
        meta.SizeChanged += (_, _) =>
        {
            var narrow = meta.Width is > 0 and < 130;
            Grid.SetRow(_dots, narrow ? 1 : 0);
            Grid.SetColumn(_dots, narrow ? 0 : 1);
            _dots.HorizontalOptions = narrow ? LayoutOptions.Start : LayoutOptions.End;
        };
        var grid = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)] };
        grid.Add(_thumb, 0, 0);
        grid.Add(texts, 0, 1);
        if (onMore is not null)
        {
            var more = Ui.CircleButton(Icons.More, GoodPixel.App.Resources.Strings.AppResources.MoreActions, () => Item is { } i ? onMore(i) : Task.CompletedTask, 40);
            more.HorizontalOptions = LayoutOptions.End;
            more.VerticalOptions = LayoutOptions.Start;
            more.Margin = new Thickness(6);
            more.Opacity = 0.92;
            grid.Add(more, 0, 0);
        }

        _card = Ui.Card(grid, 0);
        _card.Margin = new Thickness(6);
        _card.StrokeShape = new RoundRectangle { CornerRadius = 16 };
        Content = _card;
        _thumb.SizeChanged += (_, _) =>
        {
            if (_thumb.Width > 0 && Math.Abs(_thumb.HeightRequest - _thumb.Width) > 0.5)
            {
                _thumb.HeightRequest = _thumb.Width;
            }
        };
        _suppressTap = () => false;
        if (onLongPress is not null)
        {
            LongPress.Attach(_card, () => Item is { } i ? onLongPress(i) : Task.CompletedTask, out _suppressTap);
        }

        Ui.MakeButton(_card, string.Empty, () => !_suppressTap() && Item is { } i ? onTap(i) : Task.CompletedTask);
    }

    public LibraryItem? Item { get; private set; }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is LibraryItem item)
        {
            Set(item);
        }
    }

    public void Set(LibraryItem item)
    {
        Item = item;
        _thumb.Item = item;
        _title.Text = item.Title;
        _category.Text = item.Category;
        _dots.Level = item.Difficulty;
        if (_artwork)
        {
            var inProgress = item.Status == ProgressStatus.InProgress;
            _percent!.Text = inProgress ? Labels.Format(GoodPixel.App.Resources.Strings.AppResources.PercentFormat, item.Percent) : string.Empty;
            _percent.IsVisible = inProgress;
            _bar!.IsVisible = inProgress;
            UpdateBar();
        }

        SemanticProperties.SetDescription(_card, Labels.Describe(item));
    }

    private void UpdateBar()
    {
        if (_bar is { Width: > 0 } && _barFill is not null && Item is { } item)
        {
            _barFill.WidthRequest = _bar.Width * Math.Clamp(item.Percent, 0, 100) / 100.0;
        }
    }
}

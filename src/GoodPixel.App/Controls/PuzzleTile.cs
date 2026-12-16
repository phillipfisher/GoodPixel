using GoodPixel.App.Infrastructure;
using GoodPixel.Core.Library;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Controls;

/// <summary>Library card: square thumbnail, title, category and difficulty dots. Built for CollectionView recycling.</summary>
public sealed class PuzzleTile : ContentView
{
    private readonly PuzzleThumb _thumb = new();
    private readonly Label _title;
    private readonly Label _category;
    private readonly DifficultyDots _dots = new(Core.Difficulty.Beginner);
    private readonly Border _card;
    private readonly Func<bool> _suppressTap;

    public PuzzleTile(Func<LibraryItem, Task> onTap, Func<LibraryItem, Task>? onLongPress = null, Func<LibraryItem, Task>? onMore = null)
    {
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
        var texts = new VerticalStackLayout { Spacing = 2, Padding = new Thickness(10, 8, 10, 10), Children = { _title, meta } };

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
        SemanticProperties.SetDescription(_card, Labels.Describe(item));
    }
}

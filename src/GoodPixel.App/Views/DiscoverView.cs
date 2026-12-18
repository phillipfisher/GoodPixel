using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Core;
using GoodPixel.Core.Library;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Views;

/// <summary>Discover: search, category chips, difficulty/progress filters, sort and an adaptive grid of real tiles.</summary>
public sealed class DiscoverView : TabView
{
    private const double MinTileWidth = 112;
    private readonly CollectionView _list;
    private readonly GridItemsLayout _layout = new(2, ItemsLayoutOrientation.Vertical);
    private readonly Entry _search;
    private readonly HorizontalStackLayout _chips = new() { Spacing = 8, Padding = new Thickness(Theme.PagePadding, 2) };
    private readonly Label _sortLabel;
    private readonly Label _difficultyLabel;
    private readonly HorizontalStackLayout _difficultyDots = new() { Spacing = 2, VerticalOptions = LayoutOptions.Center };
    private readonly Border _filterBadge;
    private readonly Border _offline;
    private readonly VerticalStackLayout _empty;
    private readonly Label _emptyTitle;
    private readonly Label _emptyText;
    private readonly Button _emptyButton;
    private IReadOnlyList<string> _categories = [];
    private LibraryQuery _query = new();
    private bool _dirty = true;
    private CancellationTokenSource? _searchDebounce;

    public DiscoverView()
    {
        _search = new Entry
        {
            Placeholder = AppResources.SearchPlaceholder,
            FontSize = 16,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Search,
            VerticalOptions = LayoutOptions.Center,
            BackgroundColor = Colors.Transparent,
        };
        _search.Themed(Entry.TextColorProperty, Theme.Text).Themed(Entry.PlaceholderColorProperty, Theme.TextSecondary);
        SemanticProperties.SetDescription(_search, AppResources.SearchPlaceholder);
        _search.TextChanged += (_, _) => DebounceSearch();
        var searchRow = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 8, Padding = new Thickness(14, 2) };
        searchRow.Add(new IconView(Icons.Search, 24) { VerticalOptions = LayoutOptions.Center }.Themed(IconView.ColorProperty, Theme.TextSecondary), 0);
        searchRow.Add(_search, 1);
        var searchCard = Ui.Card(searchRow, 0);
        searchCard.StrokeShape = new RoundRectangle { CornerRadius = 26 };
        searchCard.MinimumHeightRequest = 52;

        var filterButton = Ui.CircleButton(Icons.Filter, AppResources.Filters, OpenFiltersAsync, 52);
        _filterBadge = new Border { WidthRequest = 12, HeightRequest = 12, StrokeShape = new Ellipse(), StrokeThickness = 0, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start, InputTransparent = true, IsVisible = false }
            .Themed(VisualElement.BackgroundColorProperty, Theme.Accent);
        var filterHost = new Grid { Children = { filterButton, _filterBadge } };
        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10, Padding = new Thickness(Theme.PagePadding, 4, Theme.PagePadding, 0) };
        top.Add(searchCard, 0);
        top.Add(filterHost, 1);

        // Free-scrolling (no snap points) so any number of categories fits.
        var chipScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HorizontalOptions = LayoutOptions.Fill,
            Content = _chips,
        };

        _sortLabel = Ui.Text(string.Empty, 15, bold: true);
        _sortLabel.VerticalOptions = LayoutOptions.Center;
        var sortPill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(14, 8),
            MinimumHeightRequest = Theme.MinTouch - 4,
            Content = new HorizontalStackLayout { Spacing = 6, Children = { _sortLabel, new IconView(Icons.ChevronDown, 18) { VerticalOptions = LayoutOptions.Center } } },
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        Ui.MakeButton(sortPill, AppResources.Sort, OpenSortAsync);

        _difficultyLabel = Ui.Text(string.Empty, 15, bold: true);
        _difficultyLabel.VerticalOptions = LayoutOptions.Center;
        var diffRow = new HorizontalStackLayout { Spacing = 6, Margin = new Thickness(4, 0, 0, 0), Children = { _difficultyLabel, _difficultyDots } };

        // Wraps the difficulty selector under the sort pill on narrow phones.
        var controls = new FlexLayout
        {
            Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap,
            JustifyContent = Microsoft.Maui.Layouts.FlexJustify.SpaceBetween,
            AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Center,
            Padding = new Thickness(Theme.PagePadding, 0),
            Children = { sortPill, diffRow },
        };

        _offline = Ui.InfoNote(Icons.Offline, AppResources.OfflineNote);
        _offline.Margin = new Thickness(Theme.PagePadding, 0);
        _offline.IsVisible = false;

        var header = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 0, 0, 6), Children = { top, chipScroll, controls, _offline } };

        _emptyTitle = Ui.Title(string.Empty, 22);
        _emptyText = Ui.Text(string.Empty, 16, secondary: true, align: TextAlignment.Center);
        _emptyButton = Ui.Primary(AppResources.ClearFilters, () =>
        {
            _search.Text = string.Empty;
            _query = new LibraryQuery { Sort = _query.Sort };
            Refresh(force: true);
            return Task.CompletedTask;
        });
        _emptyButton.HorizontalOptions = LayoutOptions.Center;
        _empty = new VerticalStackLayout
        {
            Spacing = 12,
            Padding = new Thickness(32, 40),
            Children = { Ui.IconBadge(Icons.Search, size: 72), _emptyTitle, _emptyText, _emptyButton },
        };
        ((View)_empty[0]).HorizontalOptions = LayoutOptions.Center;

        _list = new CollectionView
        {
            ItemsLayout = _layout,
            EmptyView = _empty,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() => new PuzzleTile(OpenAsync, ActionsAsync)),
            Margin = new Thickness(Theme.PagePadding - 6, 0),
            ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems,
        };
        _list.SizeChanged += (_, _) => UpdateSpan();
        // The header sits above the list rather than in CollectionView.Header, where the horizontal chip
        // ScrollView was measured to its full content width and could not scroll.
        var root = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        root.Add(header, 0, 0);
        root.Add(_list, 0, 1);
        Content = root;
        Connectivity.Current.ConnectivityChanged += (_, _) => Dispatcher.Dispatch(UpdateOffline);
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

    public override void Shown()
    {
        UpdateOffline();
        Refresh(force: true);
    }

    public override void Reselected() => _list.ScrollTo(0, position: ScrollToPosition.Start, animate: !Motion.Reduced);

    private void UpdateSpan()
    {
        var width = _list.Width;
        if (width <= 0)
        {
            return;
        }

        var span = Math.Clamp((int)(width / MinTileWidth), 2, 8);
        if (_layout.Span != span)
        {
            _layout.Span = span;
        }
    }

    private void UpdateOffline() => _offline.IsVisible = Connectivity.Current.NetworkAccess != NetworkAccess.Internet && AppServices.Current.Sync.IsConfigured;

    private void DebounceSearch()
    {
        _searchDebounce?.Cancel();
        var cts = _searchDebounce = new CancellationTokenSource();
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () =>
        {
            if (!cts.IsCancellationRequested)
            {
                _query = _query with { Search = _search.Text };
                Refresh(force: true);
            }
        });
    }

    private void Refresh(bool force = false)
    {
        if (!AppServices.Current.Ready.IsCompletedSuccessfully || (!_dirty && !force))
        {
            return;
        }

        _dirty = false;
        var all = AppServices.Current.Library.DiscoverItems();
        var categories = all.Select(i => i.Category).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (_query.Category is { } c && !categories.Contains(c, StringComparer.OrdinalIgnoreCase))
        {
            _query = _query with { Category = null };
        }

        if (!categories.SequenceEqual(_categories))
        {
            _categories = categories;
        }

        var items = _query.Apply(all);
        _list.ItemsSource = items;
        var none = all.Count == 0;
        _emptyTitle.Text = none ? AppResources.DiscoverEmptyTitle : AppResources.NoResultsTitle;
        _emptyText.Text = none ? AppResources.DiscoverEmptyText : AppResources.NoResultsText;
        _emptyButton.IsVisible = !none;
        UpdateControls();
    }

    private void UpdateControls()
    {
        _chips.Clear();
        _chips.Add(Ui.Chip(AppResources.All, _query.Category is null, () => SetCategory(null), Icons.Squares));
        foreach (var c in _categories)
        {
            var cat = c;
            _chips.Add(Ui.Chip(cat, string.Equals(_query.Category, cat, StringComparison.OrdinalIgnoreCase), () => SetCategory(cat)));
        }

        _sortLabel.Text = Labels.Format(AppResources.SortFormat, Labels.Of(_query.Sort));
        var selected = _query.Difficulties is { Count: 1 } one ? one.First() : (Difficulty?)null;
        _difficultyLabel.Text = selected is { } d ? Labels.Format(AppResources.DifficultyFormat, Labels.Of(d))
            : _query.Difficulties is { Count: > 1 } many ? Labels.Format(AppResources.DifficultyFormat, string.Join(", ", many.Order().Select(Labels.Of)))
            : Labels.Format(AppResources.DifficultyFormat, AppResources.All);
        _difficultyDots.Clear();
        foreach (var level in Enum.GetValues<Difficulty>())
        {
            var lv = level;
            var on = _query.Difficulties?.Contains(lv) == true;
            var dot = new Border
            {
                WidthRequest = 18,
                HeightRequest = 18,
                StrokeShape = new Ellipse(),
                StrokeThickness = on ? 3 : 0,
                BackgroundColor = DifficultyDots.ColorFor(lv),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Center,
                InputTransparent = true,
            }.Themed(Border.StrokeProperty, Theme.Text);
            var hit = new Grid { WidthRequest = 30, HeightRequest = Theme.MinTouch, Children = { dot } };
            Ui.MakeButton(hit, on ? Labels.Format(AppResources.A11ySelected, Labels.Of(lv)) : Labels.Of(lv), () =>
            {
                _query = _query with { Difficulties = on ? null : new HashSet<Difficulty> { lv } };
                Refresh(force: true);
                return Task.CompletedTask;
            });
            _difficultyDots.Add(hit);
        }

        _filterBadge.IsVisible = _query.Category is not null || _query.Difficulties is { Count: > 0 } || _query.Status is not null;
    }

    private Task SetCategory(string? category)
    {
        _query = _query with { Category = category };
        Refresh(force: true);
        return Task.CompletedTask;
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
        // Only a started puzzle has anything to continue, restart or delete; an unstarted one just opens.
        if (this.FindAppPage() is not { } page)
        {
            return;
        }

        if (item.Status == ProgressStatus.NotStarted)
        {
            await PlayLauncher.OpenAsync(page, item.PuzzleId);
        }
        else
        {
            await ArtworkActions.ShowMenuAsync(page, item);
        }
    }

    private async Task OpenSortAsync()
    {
        if (this.FindAppPage() is not { } page)
        {
            return;
        }

        LibrarySort[] sorts = [LibrarySort.Newest, LibrarySort.Oldest, LibrarySort.TitleAscending, LibrarySort.Easiest, LibrarySort.Hardest];
        var choice = await page.ShowSheetAsync(null, AppResources.Sort, sorts.Select(s => new DialogButton(s == _query.Sort ? Labels.Format(AppResources.A11ySelected, Labels.Of(s)) : Labels.Of(s))).ToArray());
        if (choice >= 0)
        {
            _query = _query with { Sort = sorts[choice] };
            Refresh(force: true);
        }
    }

    private async Task OpenFiltersAsync()
    {
        if (this.FindAppPage() is not { } page)
        {
            return;
        }

        var draft = _query;
        var body = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(18, 8, 18, 18) };
        var title = Ui.Title(AppResources.Filters, 22);
        var sections = new VerticalStackLayout { Spacing = 14 };

        void Build()
        {
            sections.Clear();
            sections.Add(Section(AppResources.Category, [null, .. _categories], c => c ?? AppResources.All, c => string.Equals(draft.Category, c, StringComparison.OrdinalIgnoreCase) || (c is null && draft.Category is null), c => draft = draft with { Category = c }));
            sections.Add(Section<Difficulty?>(AppResources.Difficulty, [null, .. Enum.GetValues<Difficulty>().Cast<Difficulty?>()], d => d is { } v ? Labels.Of(v) : AppResources.All, d => d is null ? draft.Difficulties is not { Count: > 0 } : draft.Difficulties?.Contains(d.Value) == true, d =>
            {
                if (d is not { } v)
                {
                    draft = draft with { Difficulties = null };
                    return;
                }

                var set = new HashSet<Difficulty>(draft.Difficulties ?? new HashSet<Difficulty>());
                if (!set.Add(v))
                {
                    set.Remove(v);
                }

                draft = draft with { Difficulties = set.Count == 0 ? null : set };
            }));
            sections.Add(Section<ProgressStatus?>(AppResources.Progress, [null, ProgressStatus.NotStarted, ProgressStatus.InProgress, ProgressStatus.Completed], s => s is { } v ? Labels.Of(v) : AppResources.All, s => draft.Status == s, s => draft = draft with { Status = s }));
            sections.Add(Section(AppResources.Sort, [LibrarySort.Newest, LibrarySort.Oldest, LibrarySort.TitleAscending, LibrarySort.Easiest, LibrarySort.Hardest], Labels.Of, s => draft.Sort == s, s => draft = draft with { Sort = s }));
        }

        View Section<T>(string name, IReadOnlyList<T> values, Func<T, string> label, Func<T, bool> selected, Action<T> pick)
        {
            var flex = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Start };
            foreach (var v in values)
            {
                var value = v;
                var chip = Ui.Chip(label(value), selected(value), () =>
                {
                    pick(value);
                    Build();
                    return Task.CompletedTask;
                });
                chip.Margin = new Thickness(0, 0, 8, 8);
                flex.Add(chip);
            }

            var heading = Ui.Text(name, 17, bold: true);
            SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
            return new VerticalStackLayout { Spacing = 8, Children = { heading, flex } };
        }

        Build();
        var buttons = new Grid { ColumnDefinitions = [new(GridLength.Star), new(new GridLength(2, GridUnitType.Star))], ColumnSpacing = 12 };
        buttons.Add(Ui.Soft(AppResources.Clear, () =>
        {
            draft = new LibraryQuery { Search = _query.Search };
            Build();
            return Task.CompletedTask;
        }), 0);
        buttons.Add(Ui.Primary(AppResources.Apply, () =>
        {
            page.CloseOverlay(1);
            return Task.CompletedTask;
        }), 1);
        body.Add(title);
        body.Add(new ScrollView { Content = sections, MaximumHeightRequest = 460 });
        body.Add(buttons);
        if (await page.ShowBottomSheetAsync(body, title) == 1)
        {
            _query = draft with { Search = _query.Search };
            Refresh(force: true);
        }
    }
}

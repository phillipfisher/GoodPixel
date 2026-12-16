using GoodPixel.App.Infrastructure;

namespace GoodPixel.App.Pages;

/// <summary>
/// Secondary screen: logo header with back button and section subtitle, then a scrollable column limited to a
/// readable width on tablets. Back gestures/buttons pop the page.
/// </summary>
public class SubPage : AppPage
{
    private readonly VerticalStackLayout _column;

    public SubPage(string section)
    {
        _column = new VerticalStackLayout
        {
            Spacing = Theme.Gap + 4,
            Padding = new Thickness(Theme.PagePadding, 4, Theme.PagePadding, 110),
            MaximumWidthRequest = Theme.MaxContentWidth,
        };
        Scroll = new ScrollView { Content = _column };
        var grid = new Grid { RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)] };
        var header = Ui.Header(section, OnBackAsync);
        header.MaximumWidthRequest = Theme.MaxContentWidth;
        grid.Add(header, 0, 0);

        // Decorative backdrop; content scrolls over it and the column's bottom padding keeps the last item clear.
        grid.Add(new Controls.LandscapeFooter(100), 0, 1);
        grid.Add(Scroll, 0, 1);
        Body = grid;
    }

    public ScrollView Scroll { get; }

    public VerticalStackLayout Column => _column;

    public void Add(View v) => _column.Add(v);

    public void Clear() => _column.Clear();

    protected virtual Task OnBackAsync() => Nav.PopAsync();
}

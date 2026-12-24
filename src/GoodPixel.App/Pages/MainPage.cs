using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.App.Views;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Pages;

/// <summary>Primary navigation: logo header plus Discover / My Artwork / Create / Settings. Tab views persist so
/// list position and filters survive gameplay.</summary>
public sealed class MainPage : AppPage
{
    private readonly TabView[] _views;
    private readonly Border[] _tabs = new Border[4];
    private readonly Grid _host = new();
    private readonly Grid _layout = new();
    private readonly StackLayout _header;
    private readonly Border _tabBar;
    private int _selected = -1;
    private bool _compact;
    private bool _started;

    public MainPage()
    {
        _views = [new DiscoverView(), new ArtworkView(), new CreateView(), new SettingsView()];
        foreach (var v in _views)
        {
            v.IsVisible = false;
            _host.Add(v);
        }

        _header = new StackLayout { Children = { Ui.Header(AppResources.Tagline), new Good.Frame.Controls.PlayerBadge { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center } } };
        var bar = new Grid { ColumnSpacing = 4, Padding = new Thickness(6) };
        (string Icon, string Text)[] defs =
        [
            (Icons.Compass, AppResources.TabDiscover),
            (Icons.Image, AppResources.TabArtwork),
            (Icons.Camera, AppResources.TabCreate),
            (Icons.Gear, AppResources.TabSettings),
        ];
        for (var i = 0; i < defs.Length; i++)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var index = i;
            var icon = new IconView(defs[i].Icon, 28) { HorizontalOptions = LayoutOptions.Center };
            var label = new Label { Text = defs[i].Text, FontSize = 15, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
            var tab = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                Padding = new Thickness(4, 8),
                MinimumHeightRequest = 56,
                Content = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { icon, label } },
            };
            Ui.MakeButton(tab, defs[i].Text, () =>
            {
                Select(index);
                return Task.CompletedTask;
            });
            _tabs[i] = tab;
            bar.Add(tab, i);
        }

        _tabBar = Ui.Card(bar, 0);
        _tabBar.Margin = new Thickness(Theme.PagePadding, 4, Theme.PagePadding, 8);
        _tabBar.MaximumWidthRequest = 900;
        Body = _layout;
        Layout(compact: false);
        Select(0);
        Application.Current!.RequestedThemeChanged += (_, _) => RefreshTabs();
    }

    public void Select(int index)
    {
        if (index == _selected)
        {
            _views[index].Reselected();
            return;
        }

        if (_selected >= 0)
        {
            _views[_selected].IsVisible = false;
        }

        _selected = index;
        _views[index].IsVisible = true;
        _views[index].Shown();
        RefreshTabs();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_started)
        {
            _started = true;
            IncomingFiles.Shared.Arrived += OnIncoming;
            Unloaded += (_, _) => IncomingFiles.Shared.Arrived -= OnIncoming;
            _ = StartupAsync();
        }
        else
        {
            _views[_selected].Shown();
        }
    }

    private void OnIncoming(object? sender, EventArgs e) => Dispatcher.Dispatch(() => _ = IncomingHandler.DrainAsync(this));

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        var compact = width > height && height < 520;
        if (compact != _compact)
        {
            Layout(compact);
        }
    }

    private async Task StartupAsync()
    {
        try
        {
            await AppServices.Current.Ready;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await AlertAsync(Icons.Warning, AppResources.StorageErrorTitle, AppResources.StorageErrorMessage);
            return;
        }

        foreach (var v in _views)
        {
            v.LibraryReady();
        }

        await IncomingHandler.DrainAsync(this);
    }

    private void Layout(bool compact)
    {
        _compact = compact;
        _header.Orientation = compact ? StackOrientation.Horizontal : StackOrientation.Vertical;
        _layout.Clear();
        _layout.RowDefinitions.Clear();
        _layout.ColumnDefinitions.Clear();
        if (compact)
        {
            // Phone landscape: logo and tabs share one row to leave room for content.
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            _layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            _layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _layout.Add(_header, 0, 0);
            _layout.Add(_tabBar, 1, 0);
            _layout.Add(_host, 0, 1);
            Grid.SetColumnSpan(_host, 2);
        }
        else
        {
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            _layout.Add(_header, 0, 0);
            _layout.Add(_tabBar, 0, 1);
            _layout.Add(_host, 0, 2);
            Grid.SetColumnSpan(_host, 1);
        }
    }

    private void RefreshTabs()
    {
        for (var i = 0; i < _tabs.Length; i++)
        {
            var selected = i == _selected;
            var tab = _tabs[i];
            tab.Themed(VisualElement.BackgroundColorProperty, selected ? Theme.Accent : Theme.Surface);
            var stack = (VerticalStackLayout)tab.Content!;
            ((IconView)stack[0]).Themed(IconView.ColorProperty, selected ? Theme.OnAccent : Theme.Text);
            ((Label)stack[1]).Themed(Label.TextColorProperty, selected ? Theme.OnAccent : Theme.Text);
            ((Label)stack[1]).FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
            var name = ((Label)stack[1]).Text;
            SemanticProperties.SetDescription(tab, selected ? string.Format(AppResources.A11ySelectedTab, name) : string.Format(AppResources.A11yTab, name));
        }
    }
}

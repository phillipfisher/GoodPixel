using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Storage.Settings;
using Microsoft.Maui.Controls.Shapes;
using AppTheme = GoodPixel.Storage.Settings.AppTheme;

namespace GoodPixel.App.Pages;

/// <summary>Appearance: System (default), Light or Dark, each with a small preview. Applies immediately.</summary>
public sealed class AppearancePage : SubPage
{
    private static readonly (AppTheme Theme, string Title, string Subtitle)[] Options =
    [
        (AppTheme.System, AppResources.ThemeSystem, AppResources.ThemeSystemSubtitle),
        (AppTheme.Light, AppResources.ThemeLight, AppResources.ThemeLightSubtitle),
        (AppTheme.Dark, AppResources.ThemeDark, AppResources.ThemeDarkSubtitle),
    ];

    private readonly VerticalStackLayout _options = new() { Spacing = 8, Padding = new Thickness(8) };

    public AppearancePage()
        : base(AppResources.TabSettings)
    {
        Add(Ui.Card(new Grid { Padding = new Thickness(14, 12), Children = { Ui.ScreenTitle(AppResources.Appearance, AppResources.AppearanceSubtitle, Icons.Brush) } }));
        Add(Ui.Card(_options, 0));
        Build();
    }

    private void Build()
    {
        _options.Clear();
        var current = AppServices.Current.Settings.Current.Theme;
        foreach (var o in Options)
        {
            _options.Add(OptionCard(o.Theme, o.Title, o.Subtitle, o.Theme == current));
        }
    }

    private View OptionCard(AppTheme theme, string title, string subtitle, bool selected)
    {
        var dot = new Border
        {
            WidthRequest = 14,
            HeightRequest = 14,
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            IsVisible = selected,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Accent);
        var radio = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            StrokeThickness = 2,
            StrokeShape = new Ellipse(),
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = dot,
        }.Themed(Border.StrokeProperty, selected ? Theme.Accent : Theme.TextSecondary);

        var texts = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Text(title, 18, bold: true), Ui.Text(subtitle, 14, secondary: true) },
        };
        var preview = theme switch
        {
            AppTheme.Light => Preview(dark: false),
            AppTheme.Dark => Preview(dark: true),
            _ => SplitPreview(),
        };
        var grid = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            ColumnSpacing = 14,
            Padding = new Thickness(14, 12),
        };
        grid.Add(radio, 0);
        grid.Add(texts, 1);
        grid.Add(preview, 2);
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            StrokeThickness = selected ? 2 : 0,
            Content = grid,
        }.Themed(VisualElement.BackgroundColorProperty, selected ? Theme.AccentSoft : Theme.Surface).Themed(Border.StrokeProperty, Theme.Accent);
        Ui.MakeButton(card, title, () =>
        {
            if (AppServices.Current.Settings.Current.Theme != theme)
            {
                AppServices.Current.Settings.Update(s => s with { Theme = theme });
            }

            Dispatcher.Dispatch(Build);
            return Task.CompletedTask;
        });
        var description = $"{title}. {subtitle}";
        SemanticProperties.SetDescription(card, selected ? Labels.Format(AppResources.A11ySelected, description) : description);
        return card;
    }

    private static View Preview(bool dark)
    {
        var surface = dark ? Theme.Surface.Dark : Theme.Surface.Light;
        var line = dark ? Theme.SurfaceAlt.Dark : Theme.SurfaceAlt.Light;
        var accent = dark ? Theme.Accent.Dark : Theme.Accent.Light;
        var stack = new VerticalStackLayout { Spacing = 7, Padding = new Thickness(10, 10), Children = { new BoxView { HeightRequest = 10, CornerRadius = 5, Color = line } } };
        for (var i = 0; i < 2; i++)
        {
            stack.Add(new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new BoxView { WidthRequest = 14, HeightRequest = 14, CornerRadius = 3, Color = accent },
                    new BoxView { WidthRequest = 54, HeightRequest = 6, CornerRadius = 3, Color = line, VerticalOptions = LayoutOptions.Center },
                },
            });
        }

        var b = new Border
        {
            WidthRequest = 100,
            HeightRequest = 78,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            StrokeThickness = 1,
            Stroke = dark ? Theme.Divider.Dark : Theme.Divider.Light,
            BackgroundColor = surface,
            Content = stack,
            VerticalOptions = LayoutOptions.Center,
        };
        AutomationProperties.SetIsInAccessibleTree(b, false);
        return b;
    }

    private static View SplitPreview()
    {
        var light = Preview(dark: false);
        var dark = Preview(dark: true);
        dark.Clip = new RectangleGeometry(new Rect(50, 0, 50, 78));
        var g = new Grid { WidthRequest = 100, HeightRequest = 78, VerticalOptions = LayoutOptions.Center, Children = { light, dark } };
        AutomationProperties.SetIsInAccessibleTree(g, false);
        return g;
    }
}

/// <summary>Gameplay: explains the gestures (no forced tutorial) and hosts the shared Smart Fill switch.</summary>
public sealed class GameplayPage : SubPage
{
    public GameplayPage()
        : base(AppResources.TabSettings)
    {
        Add(Ui.Card(new Grid { Padding = new Thickness(14, 12), Children = { Ui.ScreenTitle(AppResources.Gameplay, AppResources.GameplayPageSubtitle, Icons.Gamepad) } }));
        Add(Ui.RowsCard(
            Ui.Row(Icons.Tap, AppResources.TapToColor, AppResources.TapToColorSubtitle),
            Ui.Row(Icons.Drag, AppResources.DragToMove, AppResources.DragToMoveSubtitle),
            Ui.Row(Icons.Pinch, AppResources.PinchToZoom, AppResources.PinchToZoomSubtitle),
            Ui.Row(Icons.Hold, AppResources.HoldToPaint, AppResources.HoldToPaintSubtitle),
            Ui.Row(Icons.Palette, AppResources.ChooseColors, AppResources.ChooseColorsSubtitle)));
        var smart = Views.SettingsRows.Switch(Icons.Sparkles, AppResources.SmartFill, AppResources.SmartFillSubtitle, AppServices.Current.Settings.Current.SmartFill, (x, v) => x with { SmartFill = v }, out _);
        Add(Ui.Card(smart));
        Add(Ui.InfoNote(Icons.Gear, AppResources.QuickSettingsNote));
    }
}

/// <summary>Accessibility: follows system text size and reduced motion; optional higher-contrast grid (default off).</summary>
public sealed class AccessibilityPage : SubPage
{
    public AccessibilityPage()
        : base(AppResources.TabSettings)
    {
        Add(Ui.Card(new Grid { Padding = new Thickness(14, 12), Children = { Ui.ScreenTitle(AppResources.Accessibility, AppResources.AccessibilitySubtitle, Icons.Accessibility) } }));
        Add(Ui.RowsCard(
            Ui.Row(Icons.TextSize, AppResources.FollowTextSize, AppResources.FollowTextSizeSubtitle),
            Ui.Row(Icons.Motion, AppResources.ReduceMotion, Motion.Reduced ? AppResources.ReduceMotionOn : AppResources.ReduceMotionOff)));

        var row = Views.SettingsRows.Switch(Icons.Grid, AppResources.HighContrastGrid, AppResources.HighContrastGridSubtitle, AppServices.Current.Settings.Current.HighContrastGrid, (x, v) => x with { HighContrastGrid = v }, out _);
        var arrow = new Controls.IconView("M5 12h14 M13 6l6 6-6 6", 28) { VerticalOptions = LayoutOptions.Center }.Themed(Controls.IconView.ColorProperty, Theme.Accent);
        var preview = new HorizontalStackLayout
        {
            Spacing = 14,
            HorizontalOptions = LayoutOptions.Center,
            Padding = new Thickness(0, 4, 0, 16),
            Children = { GridSample(highContrast: false), arrow, GridSample(highContrast: true) },
        };
        SemanticProperties.SetDescription(preview, AppResources.GridPreviewDescription);
        AutomationProperties.SetIsInAccessibleTree(preview, true);
        Add(Ui.Card(new VerticalStackLayout { Children = { row, preview } }));
        Add(Ui.InfoNote(Icons.Info, AppResources.ScreenReaderNote));
    }

    private static View GridSample(bool highContrast)
    {
        var line = highContrast ? Color.FromArgb("#141A46") : Color.FromArgb("#C9C6DC");
        var gap = highContrast ? 3 : 1;
        var g = new Grid { ColumnSpacing = gap, RowSpacing = gap, Padding = gap, BackgroundColor = line };
        for (var i = 0; i < 3; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(34));
        }

        g.RowDefinitions.Add(new RowDefinition(34));
        g.RowDefinitions.Add(new RowDefinition(34));
        for (var i = 0; i < 6; i++)
        {
            g.Add(new Label
            {
                Text = (i + 1).ToString(System.Globalization.CultureInfo.CurrentCulture),
                BackgroundColor = Colors.White,
                TextColor = Color.FromArgb("#141A46"),
                FontSize = 16,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            }, i % 3, i / 3);
        }

        var b = new Border { StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 6 }, Content = g, VerticalOptions = LayoutOptions.Center }
            .Themed(Border.StrokeProperty, (Colors.Transparent, Theme.TextSecondary.Dark));
        AutomationProperties.SetIsInAccessibleTree(b, false);
        return b;
    }
}

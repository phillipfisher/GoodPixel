using GoodPixel.App.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Infrastructure;

/// <summary>Small factory for the consistent card/row/button vocabulary used across screens.</summary>
public static class Ui
{
    public static Label Text(string text, double size = 16, bool bold = false, bool secondary = false, TextAlignment align = TextAlignment.Start)
    {
        var l = new Label
        {
            Text = text,
            FontSize = size,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            HorizontalTextAlignment = align,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        return l.Themed(Label.TextColorProperty, secondary ? Theme.TextSecondary : Theme.Text);
    }

    public static Label Title(string text, double size = 28, TextAlignment align = TextAlignment.Center)
    {
        var l = Text(text, size, bold: true, align: align);
        SemanticProperties.SetHeadingLevel(l, SemanticHeadingLevel.Level1);
        return l;
    }

    public static Border Card(View content, double padding = 4)
    {
        var b = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = Theme.CardRadius },
            StrokeThickness = 0,
            Padding = padding,
            Content = content,
            Shadow = new Shadow { Radius = 14, Opacity = 0.18f, Offset = new Point(0, 4), Brush = new SolidColorBrush(Color.FromArgb("#5A3FB0")) },
        };
        b.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        return b;
    }

    public static Border RowsCard(params View[] rows)
    {
        var stack = new VerticalStackLayout();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                stack.Add(Divider());
            }

            stack.Add(rows[i]);
        }

        return Card(stack);
    }

    public static BoxView Divider() =>
        new BoxView { HeightRequest = 1, Margin = new Thickness(72, 0, 12, 0) }.Themed(BoxView.ColorProperty, Theme.Divider);

    public static Border IconBadge(string icon, bool danger = false, double size = 44)
    {
        var iv = new IconView(icon, size * 0.6);
        if (danger)
        {
            iv.Themed(IconView.ColorProperty, Theme.Danger);
        }

        var b = new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = size * 0.3 },
            Content = iv,
            VerticalOptions = LayoutOptions.Center,
        };
        iv.HorizontalOptions = LayoutOptions.Center;
        iv.VerticalOptions = LayoutOptions.Center;
        return b.Themed(VisualElement.BackgroundColorProperty, danger ? Theme.DangerSoft : Theme.AccentSoft);
    }

    /// <summary>Icon + title/subtitle + optional accessory. Tappable rows announce as buttons.</summary>
    public static Grid Row(string icon, string title, string? subtitle = null, View? accessory = null, Func<Task>? onTap = null, bool danger = false)
    {
        var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        var t = Text(title, 17, bold: true);
        if (danger)
        {
            t.Themed(Label.TextColorProperty, Theme.Danger);
        }

        texts.Add(t);
        if (!string.IsNullOrEmpty(subtitle))
        {
            texts.Add(Text(subtitle, 14, secondary: true));
        }

        var grid = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(56), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 12,
            Padding = new Thickness(12, 10),
            MinimumHeightRequest = 60,
        };
        grid.Add(IconBadge(icon, danger), 0);
        grid.Add(texts, 1);
        if (accessory is null && onTap is not null)
        {
            accessory = new IconView(Icons.Chevron, 22).Themed(IconView.ColorProperty, Theme.TextSecondary);
            accessory.VerticalOptions = LayoutOptions.Center;
        }

        if (accessory is not null)
        {
            grid.Add(accessory, 2);
        }

        if (onTap is not null)
        {
            MakeButton(grid, string.IsNullOrEmpty(subtitle) ? title : $"{title}. {subtitle}", onTap);
        }

        return grid;
    }

    public static Switch Toggle(bool value)
    {
        var sw = new Switch { IsToggled = value, VerticalOptions = LayoutOptions.Center, ThumbColor = Colors.White };
        return sw.Themed(Switch.OnColorProperty, Theme.Accent);
    }

    public static Grid SwitchRow(string icon, string title, string? subtitle, bool value, Action<bool> changed)
    {
        var sw = Toggle(value);
        SemanticProperties.SetDescription(sw, title);
        if (!string.IsNullOrEmpty(subtitle))
        {
            SemanticProperties.SetHint(sw, subtitle);
        }

        sw.Toggled += (_, e) => changed(e.Value);
        var row = Row(icon, title, subtitle, sw);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => sw.IsToggled = !sw.IsToggled;
        row.GestureRecognizers.Add(tap);
        return row;
    }

    public static void MakeButton(View view, string description, Func<Task> onTap)
    {
        SemanticProperties.SetDescription(view, description);
        AutomationProperties.SetIsInAccessibleTree(view, true);
        var busy = false;
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (busy)
            {
                return;
            }

            busy = true;
            try
            {
                await view.FadeToAsync(0.6, 60);
                await view.FadeToAsync(1, 90);
                await onTap();
            }
            finally
            {
                busy = false;
            }
        };
        view.GestureRecognizers.Add(tap);
    }

    public static Button Primary(string text, Func<Task> onClick) => StyledButton(text, onClick, Theme.Accent, Theme.OnAccent);

    public static Button Secondary(string text, Func<Task> onClick) => StyledButton(text, onClick, Theme.Surface, Theme.Text, outline: true);

    /// <summary>Full-width pill button with a leading icon (Primary or outlined Secondary look).</summary>
    public static Border IconButton(string icon, string text, Func<Task> onClick, bool primary)
    {
        var fg = primary ? Theme.OnAccent : Theme.Text;
        var iv = new IconView(icon, 22) { VerticalOptions = LayoutOptions.Center }.Themed(IconView.ColorProperty, fg);
        var label = new Label { Text = text, FontSize = 18, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }.Themed(Label.TextColorProperty, fg);
        var b = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 26 },
            StrokeThickness = primary ? 0 : 1,
            MinimumHeightRequest = 52,
            Padding = new Thickness(20, 12),
            Content = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { iv, label } },
        }.Themed(VisualElement.BackgroundColorProperty, primary ? Theme.Accent : Theme.Surface).Themed(Border.StrokeProperty, Theme.Divider);
        MakeButton(b, text, onClick);
        return b;
    }

    public static Button Danger(string text, Func<Task> onClick) => StyledButton(text, onClick, Theme.Danger, Theme.OnAccent);

    public static Button DangerSoft(string text, Func<Task> onClick) => StyledButton(text, onClick, Theme.DangerSoft, Theme.Danger);

    public static Button Soft(string text, Func<Task> onClick) => StyledButton(text, onClick, Theme.SurfaceAlt, Theme.Text);

    private static Button StyledButton(string text, Func<Task> onClick, (Color, Color) bg, (Color, Color) fg, bool outline = false)
    {
        var b = new Button
        {
            Text = text,
            FontSize = 18,
            FontAttributes = FontAttributes.Bold,
            CornerRadius = 26,
            MinimumHeightRequest = 52,
            Padding = new Thickness(20, 12),
            BorderWidth = outline ? 1 : 0,
        };
        b.Themed(VisualElement.BackgroundColorProperty, bg).Themed(Button.TextColorProperty, fg);
        if (outline)
        {
            b.Themed(Button.BorderColorProperty, Theme.Divider);
        }

        var busy = false;
        b.Clicked += async (_, _) =>
        {
            if (busy)
            {
                return;
            }

            busy = true;
            try
            {
                await onClick();
            }
            finally
            {
                busy = false;
            }
        };
        return b;
    }

    public static Border CircleButton(string icon, string description, Func<Task> onTap, double size = 48)
    {
        var iv = new IconView(icon, size * 0.5).Themed(IconView.ColorProperty, Theme.Text);
        iv.HorizontalOptions = LayoutOptions.Center;
        iv.VerticalOptions = LayoutOptions.Center;
        var b = new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            Content = iv,
            Shadow = new Shadow { Radius = 10, Opacity = 0.18f, Offset = new Point(0, 2), Brush = new SolidColorBrush(Color.FromArgb("#5A3FB0")) },
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
        };
        b.Themed(VisualElement.BackgroundColorProperty, Theme.Surface);
        MakeButton(b, description, onTap);
        return b;
    }

    public static Border Chip(string text, bool selected, Func<Task> onTap, string? icon = null)
    {
        var content = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (icon is not null)
        {
            content.Add(new IconView(icon, 18) { VerticalOptions = LayoutOptions.Center });
        }

        var label = Text(text, 15, bold: selected);
        label.VerticalOptions = LayoutOptions.Center;
        content.Add(label);
        var b = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(14, 8),
            MinimumHeightRequest = Theme.MinTouch - 4,
            StrokeThickness = selected ? 2 : 0,
            Content = content,
        };
        b.Themed(VisualElement.BackgroundColorProperty, selected ? Theme.AccentSoft : Theme.Surface).Themed(Border.StrokeProperty, Theme.Accent);
        MakeButton(b, text, onTap);
        SemanticProperties.SetDescription(b, selected ? string.Format(Resources.Strings.AppResources.A11ySelected, text) : text);
        return b;
    }

    /// <summary>Logo header: rainbow mark + "Good Pixel" + small letter-spaced subtitle, optional back button.</summary>
    public static Grid Header(string subtitle, Func<Task>? onBack = null)
    {
        var name = new Label { Text = "Good Pixel", FontSize = 30, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        name.Themed(Label.TextColorProperty, Theme.Text);
        var sub = new Label { Text = subtitle, FontSize = 12, CharacterSpacing = 4, HorizontalTextAlignment = TextAlignment.Center };
        sub.Themed(Label.TextColorProperty, Theme.Text);
        var words = new VerticalStackLayout { Spacing = -2, VerticalOptions = LayoutOptions.Center, Children = { name, sub } };
        var logo = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center, Children = { new PixelMark(48) { VerticalOptions = LayoutOptions.Center }, words } };
        SemanticProperties.SetDescription(logo, $"Good Pixel, {subtitle}");
        AutomationProperties.SetIsInAccessibleTree(logo, true);

        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(56), new ColumnDefinition(GridLength.Star), new ColumnDefinition(56)], Padding = new Thickness(8, 4) };
        if (onBack is not null)
        {
            grid.Add(CircleButton(Icons.Back, Resources.Strings.AppResources.Back, onBack), 0);
        }

        grid.Add(logo, 1);
        return grid;
    }

    /// <summary>Screen title block below the header (large heading, optional subtitle, optional icon).</summary>
    public static View ScreenTitle(string title, string? subtitle = null, string? icon = null)
    {
        var texts = new VerticalStackLayout { Spacing = 4 };
        var align = icon is null ? TextAlignment.Center : TextAlignment.Start;
        texts.Add(Title(title, 26, align));
        if (!string.IsNullOrEmpty(subtitle))
        {
            texts.Add(Text(subtitle, 15, secondary: true, align: align));
        }

        if (icon is null)
        {
            return texts;
        }

        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)], ColumnSpacing = 14 };
        grid.Add(IconBadge(icon, size: 60), 0);
        texts.VerticalOptions = LayoutOptions.Center;
        grid.Add(texts, 1);
        return grid;
    }

    public static Border InfoNote(string icon, string text)
    {
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)], ColumnSpacing = 12, Padding = new Thickness(16, 14) };
        var iv = new IconView(icon, 26) { VerticalOptions = LayoutOptions.Center };
        grid.Add(iv, 0);
        grid.Add(Text(text, 15, secondary: true), 1);
        return Card(grid);
    }
}

using GoodPixel.App.Controls;
using GoodPixel.App.Resources.Strings;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Infrastructure;

public enum DialogStyle
{
    Normal,
    Danger,
}

public sealed record DialogButton(string Text, DialogStyle Style = DialogStyle.Normal, bool IsCancel = false);

/// <summary>
/// Base page: themed background, safe-area aware content plus an overlay layer for the app's own rounded dialogs,
/// action sheets and transient notices (so they match the design system and work with screen readers).
/// </summary>
public class AppPage : ContentPage
{
    private readonly Grid _root = new();
    private readonly Grid _overlay = new() { IsVisible = false };
    private readonly Border _toast;
    private readonly Label _toastLabel;
    private View? _body;
    private TaskCompletionSource<int>? _pending;
    private int _cancelIndex = -1;
    private CancellationTokenSource? _toastCts;

    public AppPage()
    {
        NavigationPage.SetHasNavigationBar(this, false);
#if WINDOWS
        // Every page has its own Back control; don't also show WinUI's title-bar back button.
        NavigationPage.SetHasBackButton(this, false);
#endif
        this.Themed(BackgroundColorProperty, Theme.Background);
        _toastLabel = new Label { FontSize = 15, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.WordWrap }.Themed(Label.TextColorProperty, Theme.OnAccent);
        _toast = new Border
        {
            Content = _toastLabel,
            Padding = new Thickness(18, 12),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(24, 0, 24, 36),
            MaximumWidthRequest = 520,
            IsVisible = false,
            InputTransparent = true,
        }.Themed(VisualElement.BackgroundColorProperty, Theme.Text);
        _root.Add(_overlay);
        _root.Add(_toast);
        base.Content = _root;
    }

    /// <summary>The page body (use instead of <see cref="ContentPage.Content"/>).</summary>
    public View? Body
    {
        get => _body;
        set
        {
            if (_body is not null)
            {
                _root.Remove(_body);
            }

            _body = value;
            if (value is not null)
            {
                _root.Insert(0, value);
            }
        }
    }

    public bool IsDialogOpen => _overlay.IsVisible;

    protected override bool OnBackButtonPressed()
    {
        if (IsDialogOpen)
        {
            if (_cancelIndex != int.MinValue)
            {
                Close(_cancelIndex);
            }

            return true;
        }

        return base.OnBackButtonPressed();
    }

    /// <summary>Shows a confirmation dialog; returns the index of the tapped button (cancel index when dismissed).</summary>
    public Task<int> ShowDialogAsync(string icon, string title, string message, params DialogButton[] buttons)
    {
        var card = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(22, 24) };
        var danger = buttons.Any(b => b.Style == DialogStyle.Danger);
        var badge = Ui.IconBadge(icon, danger, 64);
        badge.HorizontalOptions = LayoutOptions.Center;
        card.Add(badge);
        var t = Ui.Title(title, 22);
        card.Add(t);
        if (!string.IsNullOrEmpty(message))
        {
            card.Add(Ui.Text(message, 16, secondary: true, align: TextAlignment.Center));
        }

        var row = buttons.Length == 2 ? new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 12 } : null;
        var stack = row is null ? new VerticalStackLayout { Spacing = 10 } : null;
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = buttons[i];
            Button btn = b.Style == DialogStyle.Danger ? Ui.Danger(b.Text, Done) : b.IsCancel ? Ui.Soft(b.Text, Done) : Ui.Primary(b.Text, Done);
            if (row is not null)
            {
                row.Add(btn, i);
            }
            else
            {
                stack!.Add(btn);
            }

            Task Done()
            {
                Close(index);
                return Task.CompletedTask;
            }
        }

        card.Add((View?)row ?? stack!);
        _cancelIndex = Array.FindIndex(buttons, b => b.IsCancel);
        return Present(Ui.Card(card, 0), center: true, focus: t);
    }

    /// <summary>Simple information notice with a single OK.</summary>
    public Task AlertAsync(string icon, string title, string message) =>
        ShowDialogAsync(icon, title, message, new DialogButton(AppResources.Ok, IsCancel: true));

    /// <summary>Action sheet with an optional preview header; returns option index or -1 when cancelled.</summary>
    public async Task<int> ShowSheetAsync(View? header, string title, params DialogButton[] options)
    {
        var stack = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(18, 20, 18, 24) };
        if (header is not null)
        {
            stack.Add(header);
        }

        var t = Ui.Title(title, 20);
        stack.Add(t);
        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var o = options[i];
            Task Done()
            {
                Close(index);
                return Task.CompletedTask;
            }

            stack.Add(o.Style == DialogStyle.Danger ? Ui.DangerSoft(o.Text, Done) : i == 0 ? Ui.Primary(o.Text, Done) : Ui.Soft(o.Text, Done));
        }

        var cancel = Ui.Secondary(AppResources.Cancel, () =>
        {
            Close(-1);
            return Task.CompletedTask;
        });
        stack.Add(cancel);
        _cancelIndex = -1;
        return await Present(Ui.Card(FitOrScroll(stack), 0), center: true, focus: t);
    }

    /// <summary>Hosts arbitrary content as a modal card (e.g. a progress indicator). Close with <see cref="CloseOverlay"/>.</summary>
    public Task<int> ShowCustomAsync(View content, bool dismissible = true)
    {
        _cancelIndex = dismissible ? -1 : int.MinValue;
        return Present(Ui.Card(content, 0), center: true, focus: null);
    }

    /// <summary>Bottom sheet hosting arbitrary content (filters, pickers). Close with <see cref="CloseOverlay"/>.</summary>
    public Task<int> ShowBottomSheetAsync(View content, View? focus = null)
    {
        _cancelIndex = -1;
        var handle = new BoxView { WidthRequest = 44, HeightRequest = 5, CornerRadius = 3, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 10, 0, 0) }.Themed(BoxView.ColorProperty, Theme.Divider);
        AutomationProperties.SetIsInAccessibleTree(handle, false);
        var stack = new VerticalStackLayout { Children = { handle, content } };
        return Present(Ui.Card(stack, 0), center: false, focus: focus);
    }

    public void CloseOverlay(int result = -1) => Close(result);

    /// <summary>Bottom sheet with a wrapping grid of value chips; the current value is highlighted. Returns -1 on cancel.</summary>
    public Task<int> ShowChoiceAsync(string title, IReadOnlyList<string> labels, int selected)
    {
        const int columns = 3;
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        for (var c = 0; c < columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        for (var r = 0; r < (labels.Count + columns - 1) / columns; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var isSelected = i == selected;
            var label = Ui.Text(labels[i], 16, bold: true, align: TextAlignment.Center);
            label.VerticalOptions = LayoutOptions.Center;
            label.LineBreakMode = LineBreakMode.NoWrap;
            if (isSelected)
            {
                label.Themed(Label.TextColorProperty, Theme.OnAccent);
            }

            var chip = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 22 },
                Padding = new Thickness(4, 10),
                MinimumHeightRequest = Theme.MinTouch + 4,
                Content = label,
            }.Themed(VisualElement.BackgroundColorProperty, isSelected ? Theme.Accent : Theme.AccentSoft);
            Ui.MakeButton(chip, labels[i], () =>
            {
                Close(index);
                return Task.CompletedTask;
            });
            SemanticProperties.SetDescription(chip, isSelected ? Labels.Format(AppResources.A11ySelected, labels[i]) : labels[i]);
            grid.Add(chip, i % columns, i / columns);
        }

        var heading = Ui.Title(title, 20);
        var stack = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(14, 12, 14, 20), Children = { heading, grid } };
        return ShowBottomSheetAsync(FitOrScroll(stack), heading);
    }

    /// <summary>Runs <paramref name="work"/> behind a non-dismissible progress card (import processing, decoding…).</summary>
    public async Task<T> BusyAsync<T>(string message, Func<Task<T>> work)
    {
        var spinner = new ActivityIndicator { IsRunning = true, WidthRequest = 44, HeightRequest = 44, HorizontalOptions = LayoutOptions.Center }.Themed(ActivityIndicator.ColorProperty, Theme.Accent);
        var label = Ui.Text(message, 17, bold: true, align: TextAlignment.Center);
        var content = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(24, 28), Children = { spinner, label } };
        _ = ShowCustomAsync(content, dismissible: false);
        SemanticScreenReader.Default.Announce(message);
        try
        {
            return await work();
        }
        finally
        {
            Close(-1);
        }
    }

    public async void Toast(string message)
    {
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        _toastLabel.Text = message;
        _toast.Opacity = 0;
        _toast.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
        await _toast.FadeToAsync(1, 150);
        try
        {
            await Task.Delay(2800, cts.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        await _toast.FadeToAsync(0, 200);
        _toast.IsVisible = false;
    }

    // A ScrollView in a centered overlay expands to the full height on Android; only scroll when needed.
    private View FitOrScroll(View content)
    {
        if (Width <= 0 || Height <= 0)
        {
            return new ScrollView { Content = content };
        }

        var needed = content.Measure(Math.Min(440, Width - 48), double.PositiveInfinity).Height;
        return needed > Height - Padding.VerticalThickness - 64 ? new ScrollView { Content = content } : content;
    }

    private Task<int> Present(View card, bool center, View? focus)
    {
        _pending?.TrySetResult(_cancelIndex);
        _pending = new TaskCompletionSource<int>();
        _overlay.Clear();
        var scrim = new Grid { BackgroundColor = Color.FromRgba(10, 12, 40, 140) };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (_cancelIndex != int.MinValue)
            {
                Close(_cancelIndex);
            }
        };
        scrim.GestureRecognizers.Add(tap);
        AutomationProperties.SetIsInAccessibleTree(scrim, false);
        _overlay.Add(scrim);
        card.MaximumWidthRequest = center ? 440 : 640;
        card.Margin = center ? new Thickness(24) : new Thickness(8, 0, 8, 8);
        card.VerticalOptions = center ? LayoutOptions.Center : LayoutOptions.End;
        card.HorizontalOptions = LayoutOptions.Fill;
        var host = new Grid
        {
            HorizontalOptions = center ? LayoutOptions.Center : LayoutOptions.Fill,
            VerticalOptions = center ? LayoutOptions.Center : LayoutOptions.End,
            MaximumWidthRequest = center ? 488 : 656,
            RowDefinitions = [new RowDefinition(GridLength.Auto)],
        };
        if (center && Width > 0)
        {
            host.WidthRequest = Math.Min(488, Width);
        }

        if (Height > 0)
        {
            // Lets scrolling content size to fit, scrolling only when taller than the screen.
            card.MaximumHeightRequest = Math.Max(200, Height - Padding.VerticalThickness - 48);
        }

        host.Add(card);
        _overlay.Add(host);
        if (_body is not null)
        {
            _body.InputTransparent = true;
            AutomationProperties.SetExcludedWithChildren(_body, true);
        }

        _overlay.Opacity = 0;
        _overlay.IsVisible = true;
        _ = _overlay.FadeToAsync(1, Motion.Reduced ? 0u : 140u);
        if (focus is not null)
        {
            Dispatcher.Dispatch(() => focus.SetSemanticFocus());
        }

        return _pending.Task;
    }

    private void Close(int result)
    {
        if (!_overlay.IsVisible)
        {
            return;
        }

        _overlay.IsVisible = false;
        _overlay.Clear();
        if (_body is not null)
        {
            _body.InputTransparent = false;
            AutomationProperties.SetExcludedWithChildren(_body, false);
        }

        var p = _pending;
        _pending = null;
        p?.TrySetResult(result == int.MinValue ? -1 : result);
    }
}

public static class PageExtensions
{
    public static AppPage? FindAppPage(this Element e)
    {
        for (var p = e; p is not null; p = p.Parent)
        {
            if (p is AppPage page)
            {
                return page;
            }
        }

        return null;
    }
}

/// <summary>Reduced-motion preference (OS setting); animations become instant/static when set.</summary>
public static class Motion
{
    public static bool Reduced => PlatformMotion.IsReduceMotionEnabled();
}

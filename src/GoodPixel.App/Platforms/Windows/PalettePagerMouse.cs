using GoodPixel.Core.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ItemsPresenter = Microsoft.UI.Xaml.Controls.ItemsPresenter;
using ScrollViewer = Microsoft.UI.Xaml.Controls.ScrollViewer;

namespace GoodPixel.App.Controls;

/// <summary>
/// WinUI only pans the palette carousel for touch and pen. This lets a left-button mouse drag pull the pages along
/// and settle on the next / previous page on release (see <see cref="PageDrag"/>). While dragging, the page strip is
/// moved with a render transform (the carousel's mandatory snap points reject intermediate scroll offsets); on
/// release it glides to the chosen page, then the scroll offset is set to that page and the transform cleared.
/// </summary>
internal sealed class PalettePagerMouse
{
    private static readonly TimeSpan SettleDuration = TimeSpan.FromMilliseconds(180);
    private readonly FrameworkElement _host;
    private readonly Func<int> _pageCount;
    private readonly Action<bool> _dragging;
    private readonly PageDrag _drag = new();
    private ScrollViewer? _scroller;
    private TranslateTransform? _shift;
    private double _startOffset;
    private bool _active;
    private bool _settling;
    private double _fromX;
    private double _toX;
    private double _targetOffset;
    private TimeSpan? _settleStart;

    private PalettePagerMouse(FrameworkElement host, Func<int> pageCount, Action<bool> dragging)
    {
        _host = host;
        _pageCount = pageCount;
        _dragging = dragging;
        host.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), handledEventsToo: true);
        host.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnMoved), handledEventsToo: true);
        host.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), handledEventsToo: true);
        host.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnCaptureLost), handledEventsToo: true);
        host.Unloaded += (_, _) =>
        {
            if (_active)
            {
                _active = false;
                _drag.Cancel();
                if (_shift is not null)
                {
                    _shift.X = 0;
                }

                _dragging(false);
            }

            CompleteSettle();
        };
    }

    /// <summary>Hooks the carousel once its native view exists. <paramref name="dragging"/> reports drag start/end.</summary>
    public static void Attach(CarouselView pager, Func<int> pageCount, Action<bool> dragging)
    {
        pager.HandlerChanged += (_, _) =>
        {
            if (pager.Handler?.PlatformView is FrameworkElement host)
            {
                _ = new PalettePagerMouse(host, pageCount, dragging);
            }
        };
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_host);
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !point.Properties.IsLeftButtonPressed || _settling)
        {
            return;
        }

        if (_shift is null && Find<ScrollViewer>(_host) is { } scroller && Find<ItemsPresenter>(scroller) is { } strip)
        {
            _scroller = scroller;
            _shift = new TranslateTransform();
            strip.RenderTransform = _shift;
        }

        if (_scroller is null)
        {
            return;
        }

        _startOffset = _scroller.HorizontalOffset;
        _drag.Press(point.Position.X, point.Position.Y, _startOffset);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_scroller is null || _shift is null || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return;
        }

        var p = e.GetCurrentPoint(_host).Position;
        if (_drag.Move(p.X, p.Y, _scroller.ScrollableWidth) is not { } offset)
        {
            return;
        }

        if (!_active)
        {
            _active = true;
            _host.CapturePointer(e.Pointer);
            _dragging(true);
        }

        _shift.X = _startOffset - offset;
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_scroller is null || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return;
        }

        var x = e.GetCurrentPoint(_host).Position.X;
        if (_drag.Release(x, _scroller.ViewportWidth, _pageCount()) is { } page)
        {
            e.Handled = true;
            Settle(page);
        }

        _host.ReleasePointerCapture(e.Pointer);
    }

    private void OnCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_drag.Cancel() && _scroller is { ViewportWidth: > 0 } s)
        {
            Settle((int)Math.Round(_startOffset / s.ViewportWidth));
        }
    }

    private void Settle(int page)
    {
        if (!_active || _scroller is null || _shift is null)
        {
            return;
        }

        _active = false;
        _settling = true;
        var last = Math.Max(0, _pageCount() - 1);
        _targetOffset = Math.Clamp(page, 0, last) * _scroller.ViewportWidth;
        _fromX = _shift.X;
        _toX = _startOffset - _targetOffset;
        _settleStart = null;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, object e)
    {
        if (_shift is null)
        {
            CompleteSettle();
            return;
        }

        var now = ((RenderingEventArgs)e).RenderingTime;
        _settleStart ??= now;
        var t = Math.Clamp((now - _settleStart.Value) / SettleDuration, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        _shift.X = _fromX + ((_toX - _fromX) * eased);
        if (t >= 1)
        {
            CompleteSettle();
        }
    }

    private void CompleteSettle()
    {
        if (!_settling)
        {
            return;
        }

        _settling = false;
        CompositionTarget.Rendering -= OnFrame;
        if (_scroller is not null && _shift is not null)
        {
            // Swap the transform for the equivalent (page-aligned) scroll offset in the same frame.
            _scroller.ChangeView(_targetOffset, null, null, disableAnimation: true);
            _shift.X = 0;
        }

        _dragging(false);
    }

    private static T? Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (Find<T>(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}

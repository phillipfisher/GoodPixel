using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace GoodPixel.App.Services;

/// <summary>Desktop window behaviour: initial size, minimum size (DPI aware), F11 / Alt+Enter full screen.</summary>
internal static class WindowsWindowing
{
    public const int MinWidthDip = 480;
    public const int MinHeightDip = 600;
    private const int InitialWidthDip = 1100;
    private const int InitialHeightDip = 780;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmDpiChanged = 0x02E0;
    private const nuint SubclassId = 0x6F6F64;

    private delegate nint SubclassProc(nint hWnd, uint msg, nint wParam, nint lParam, nuint id, nuint data);

    // Kept alive for the lifetime of the process so the native callback never dangles.
    private static readonly SubclassProc Proc = WndProc;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point32 Reserved;
        public Point32 MaxSize;
        public Point32 MaxPosition;
        public Point32 MinTrackSize;
        public Point32 MaxTrackSize;
    }

    public static void Configure(Microsoft.UI.Xaml.Window window)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _ = SetWindowSubclass(hwnd, Proc, SubclassId, 0);
        var appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = (int)Math.Min(InitialWidthDip * scale, area.Width * 0.9);
        var height = (int)Math.Min(InitialHeightDip * scale, area.Height * 0.9);
        appWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));
        window.Content.KeyDown += (_, e) => OnKeyDown(appWindow, e);
    }

    public static void ToggleFullScreen(AppWindow window) =>
        window.SetPresenter(window.Presenter.Kind == AppWindowPresenterKind.FullScreen ? AppWindowPresenterKind.Overlapped : AppWindowPresenterKind.FullScreen);

    private static void OnKeyDown(AppWindow window, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == Windows.System.VirtualKey.F11 || (alt && e.Key == Windows.System.VirtualKey.Enter))
        {
            ToggleFullScreen(window);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Escape && window.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            window.SetPresenter(AppWindowPresenterKind.Overlapped);
            e.Handled = true;
        }
    }

    private static nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (msg == WmGetMinMaxInfo)
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            var scale = GetDpiForWindow(hWnd) / 96.0;
            info.MinTrackSize.X = (int)(MinWidthDip * scale);
            info.MinTrackSize.Y = (int)(MinHeightDip * scale);
            Marshal.StructureToPtr(info, lParam, false);
            return 0;
        }

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool SetWindowSubclass(nint hWnd, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint hWnd);
}

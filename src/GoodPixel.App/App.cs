using Good.Frame;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Services;
using GoodPixel.Content.Sync;

namespace GoodPixel.App;

public sealed class App : Application
{
    private static readonly TimeSpan ForegroundCheckInterval = TimeSpan.FromHours(1);
    private readonly GoodFrameShell _shell;
    private AppServices? _services;
    private IDispatcherTimer? _checkTimer;
    private DateTimeOffset _lastAutoCheck = DateTimeOffset.MinValue;

    public App(GoodFrameShell shell)
    {
        _shell = shell;
        FileHelpers.CleanTempFolders();
        Connectivity.Current.ConnectivityChanged += (_, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet)
            {
                MaybeAutoCheck(force: true);
            }
        };
    }

    /// <summary>Set by the page with unsaved work while it is visible.</summary>
    public static Func<Task>? SaveOpenWork { get; set; }

    /// <summary>Raised when the app is leaving the foreground so open work can be saved immediately.</summary>
    public static event EventHandler? Backgrounding;

    public static event EventHandler? Foregrounded;

    protected override Window CreateWindow(Microsoft.Maui.IActivationState? activationState)
    {
        var window = _shell.CreateWindow("Good Pixel");
        window.Stopped += (_, _) => OnBackgrounding();
        window.Deactivated += (_, _) => Backgrounding?.Invoke(this, EventArgs.Empty);
        window.Resumed += (_, _) => OnForegrounded();
        return window;
    }

    /// <summary>The main menu for the player whose services were just created.</summary>
    public static Page CreateRoot()
    {
        var nav = new NavigationPage(new MainPage());
        nav.Themed(NavigationPage.BarBackgroundColorProperty, Theme.Background);
        nav.Themed(VisualElement.BackgroundColorProperty, Theme.Background);
#if IOS
        // Owner decision: back is only the toolbar button (and Android's system back), never an iOS swipe.
        nav.HandlerChanged += (_, _) => DisableSwipeBack(nav);
        nav.Pushed += (_, _) =>
        {
            DisableSwipeBack(nav);
            nav.Dispatcher.Dispatch(() => DisableSwipeBack(nav));
        };
#endif
        return nav;
    }

#if IOS
    private static void DisableSwipeBack(NavigationPage nav)
    {
        var controller = nav.Handler as UIKit.UINavigationController
            ?? (nav.Handler as IPlatformViewHandler)?.ViewController as UIKit.UINavigationController
            ?? (nav.CurrentPage?.Handler as IPlatformViewHandler)?.ViewController?.NavigationController;
        if (controller is null)
        {
            return;
        }

        if (controller.InteractivePopGestureRecognizer is { } edgeSwipe)
        {
            edgeSwipe.Enabled = false;
        }

        // iOS 26+ also pops on a swipe that starts anywhere in the content, not just the edge.
        if (OperatingSystem.IsIOSVersionAtLeast(26) && controller.InteractiveContentPopGestureRecognizer is { } contentSwipe)
        {
            contentSwipe.Enabled = false;
        }
    }
#endif

    /// <summary>Called on the UI thread when a player's session starts.</summary>
    public async Task StartAsync(AppServices services)
    {
        _services = services;
        Theme.Apply(services.Settings.Current.Theme);
        services.Settings.Changed += (_, s) => Dispatcher.Dispatch(() =>
        {
            if (_services == services)
            {
                Theme.Apply(s.Theme);
            }
        });
        try
        {
            await services.InitializeAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // MainPage shows a storage error state from Ready's exception.
            return;
        }

        _ = services.Feedback.WarmUpAsync();
        Dispatcher.Dispatch(() =>
        {
            _checkTimer?.Stop();
            _checkTimer = Dispatcher.CreateTimer();
            _checkTimer.Interval = TimeSpan.FromMinutes(5);
            _checkTimer.Tick += (_, _) => MaybeAutoCheck(force: false);
            _checkTimer.Start();
            MaybeAutoCheck(force: true);
        });
    }

    private void OnBackgrounding()
    {
        Backgrounding?.Invoke(this, EventArgs.Empty);
        _checkTimer?.Stop();
    }

    private void OnForegrounded()
    {
        _checkTimer?.Start();
        Foregrounded?.Invoke(this, EventArgs.Empty);
        MaybeAutoCheck(force: false);
    }

    private void MaybeAutoCheck(bool force)
    {
        if (_services is not { Ready.IsCompletedSuccessfully: true } services)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var last = services.Library.Official.LastSuccessfulCheck ?? DateTimeOffset.MinValue;
        var due = force ? now - _lastAutoCheck > TimeSpan.FromMinutes(2) : now - last >= ForegroundCheckInterval && now - _lastAutoCheck >= ForegroundCheckInterval;
        if (!due)
        {
            return;
        }

        _lastAutoCheck = now;
        _ = Task.Run(() => services.CheckForContentAsync(SyncTrigger.Automatic));
    }
}

using GoodPixel.App.Services;
using Microsoft.UI.Xaml;

namespace GoodPixel.App.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => WindowsActivation.LogCrash(e.Exception);
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
        WindowsActivation.HandleLaunch();
    }
}

using Good.Frame;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Services;
using SkiaSharp.Views.Maui.Controls.Hosting;
#if WINDOWS
using Microsoft.Maui.LifecycleEvents;
#endif

namespace GoodPixel.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .UseGoodFrame<PixelGame>("good-pixel", Theme.Family);

#if WINDOWS
        builder.ConfigureLifecycleEvents(events => events.AddWindows(windows => windows.OnWindowCreated(WindowsWindowing.Configure)));
#endif

        // Entries sit inside rounded pills; drop the platform underline/border.
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("GoodPixelPlain", (handler, _) =>
        {
#if ANDROID
            handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#elif IOS
            handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
#elif WINDOWS
            handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
        });
        return builder.Build();
    }
}

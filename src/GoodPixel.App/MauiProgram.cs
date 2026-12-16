using GoodPixel.App.Services;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace GoodPixel.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp();

        builder.Services.AddSingleton(_ => AppServices.Create());

        // Entries sit inside rounded pills; drop the platform underline/border.
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("GoodPixelPlain", (handler, _) =>
        {
#if ANDROID
            handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#elif IOS
            handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
#endif
        });
        return builder.Build();
    }
}

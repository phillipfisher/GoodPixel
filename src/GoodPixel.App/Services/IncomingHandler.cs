using GoodPixel.App.Infrastructure;

namespace GoodPixel.App.Services;

public static class IncomingHandler
{
    public static Task DrainAsync(AppPage page) => Task.CompletedTask;
}

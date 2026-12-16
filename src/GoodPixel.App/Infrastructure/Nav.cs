namespace GoodPixel.App.Infrastructure;

/// <summary>Stack navigation with a re-entrancy guard so double taps cannot push a page twice.</summary>
public static class Nav
{
    private static bool _busy;

    public static INavigation? Navigation => (Application.Current?.Windows.FirstOrDefault()?.Page as NavigationPage)?.Navigation;

    public static Page? Top => Navigation?.NavigationStack.LastOrDefault();

    public static async Task PushAsync(Page page)
    {
        var nav = Navigation;
        if (nav is null || _busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await nav.PushAsync(page, animated: !Motion.Reduced);
        }
        finally
        {
            _busy = false;
        }
    }

    public static async Task PopAsync()
    {
        var nav = Navigation;
        if (nav is null || nav.NavigationStack.Count <= 1 || _busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await nav.PopAsync(animated: !Motion.Reduced);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Replaces the top page (e.g. Play → Completion) without an intermediate back entry.</summary>
    public static async Task ReplaceAsync(Page page)
    {
        var nav = Navigation;
        if (nav is null)
        {
            return;
        }

        var top = nav.NavigationStack.LastOrDefault();
        nav.InsertPageBefore(page, top!);
        await nav.PopAsync(animated: false);
    }

    public static async Task PopToRootAsync()
    {
        var nav = Navigation;
        if (nav is not null)
        {
            await nav.PopToRootAsync(animated: !Motion.Reduced);
        }
    }

    public static T? Find<T>()
        where T : Page => Navigation?.NavigationStack.OfType<T>().FirstOrDefault();
}

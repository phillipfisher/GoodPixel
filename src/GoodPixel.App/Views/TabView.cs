namespace GoodPixel.App.Views;

/// <summary>Content of one primary tab. Persistent for the app lifetime so scroll position and filters survive.</summary>
public abstract class TabView : ContentView
{
    /// <summary>Tab became visible (or the main page reappeared while it was selected).</summary>
    public virtual void Shown()
    {
    }

    /// <summary>The already-selected tab was tapped again.</summary>
    public virtual void Reselected()
    {
    }

    /// <summary>The library finished initializing.</summary>
    public virtual void LibraryReady()
    {
    }
}

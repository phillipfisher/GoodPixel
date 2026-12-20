namespace GoodPixel.App.Infrastructure;

public static class PlatformMotion
{
    /// <summary>Windows "Animation effects" off (Settings › Accessibility › Visual effects).</summary>
    public static bool IsReduceMotionEnabled()
    {
        try
        {
            return !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}

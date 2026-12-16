namespace GoodPixel.App.Infrastructure;

public static class PlatformMotion
{
    /// <summary>Android exposes "Remove animations" as a zero animator duration scale.</summary>
    public static bool IsReduceMotionEnabled()
    {
        try
        {
            var resolver = Platform.AppContext.ContentResolver;
            return resolver is not null && Android.Provider.Settings.Global.GetFloat(resolver, Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }
}

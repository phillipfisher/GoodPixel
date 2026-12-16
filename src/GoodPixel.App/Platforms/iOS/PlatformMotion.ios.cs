namespace GoodPixel.App.Infrastructure;

public static class PlatformMotion
{
    public static bool IsReduceMotionEnabled() => UIKit.UIAccessibility.IsReduceMotionEnabled;
}

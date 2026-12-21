namespace GoodPixel.Core.Geometry;

/// <summary>Where the palette sits relative to the puzzle canvas and how large it is.</summary>
public readonly record struct PlayLayoutResult(bool Side, double PanelWidth, double PanelHeight);

/// <summary>Pure responsive layout rules for the play screen (device-independent units).</summary>
public static class PlayLayout
{
    /// <summary>Width/height ratio above which the palette moves beside the canvas.</summary>
    public const double SideAspect = 1.15;

    public const double MobilePanelMax = 320;

    /// <summary>Desktop windows get a wider palette so large windows show more colours at once.</summary>
    public const double DesktopPanelMax = 440;

    public static PlayLayoutResult Compute(double width, double height, bool desktop)
    {
        var side = width > height * SideAspect;
        var max = desktop ? DesktopPanelMax : MobilePanelMax;
        var panelWidth = side ? Math.Clamp(width * 0.26, 200, max) : Math.Min(width, 720);
        return new PlayLayoutResult(side, panelWidth, side ? height : height * 0.4);
    }
}

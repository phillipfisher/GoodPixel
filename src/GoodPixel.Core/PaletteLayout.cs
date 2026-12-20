namespace GoodPixel.Core;

/// <summary>Pure paging for the palette strip. The first logical page (index 0) is Quick Settings.</summary>
public sealed class PaletteLayout
{
    public PaletteLayout(int colorCount, int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(colorCount, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ColorCount = colorCount;
        Columns = columns;
        Rows = rows;
    }

    /// <summary>Typical portrait phone: exactly 2 rows of 5.</summary>
    public static PaletteLayout Portrait(int colorCount) => new(colorCount, 5, 2);

    /// <summary>Chooses a responsive grid for available space (side panel in landscape/tablet).</summary>
    public static PaletteLayout Fit(int colorCount, double width, double height, double minTile, bool portraitPhone)
    {
        if (portraitPhone)
        {
            return Portrait(colorCount);
        }

        var columns = Math.Clamp((int)(width / minTile), 2, 8);
        var rows = Math.Clamp((int)(height / minTile), 2, 10);

        // A palette that fits on one page only takes the rows it uses, so the side panel isn't padded with empty space.
        rows = Math.Min(rows, Math.Max(1, (colorCount + columns - 1) / columns));
        return new PaletteLayout(colorCount, columns, rows);
    }

    public int ColorCount { get; }

    public int Columns { get; }

    public int Rows { get; }

    public int PerPage => Columns * Rows;

    public int ColorPageCount => Math.Max(1, (ColorCount + PerPage - 1) / PerPage);

    /// <summary>Total pages including the Quick Settings page at index 0.</summary>
    public int TotalPages => ColorPageCount + 1;

    public static bool IsSettingsPage(int page) => page == 0;

    /// <summary>Logical page (1-based colour pages) containing a palette index.</summary>
    public int PageForColor(int paletteIndex) => 1 + Math.Clamp(paletteIndex, 0, Math.Max(0, ColorCount - 1)) / PerPage;

    public IEnumerable<int> ColorsOnPage(int page)
    {
        if (page < 1 || page > ColorPageCount)
        {
            yield break;
        }

        var start = (page - 1) * PerPage;
        var end = Math.Min(ColorCount, start + PerPage);
        for (var i = start; i < end; i++)
        {
            yield return i;
        }
    }
}

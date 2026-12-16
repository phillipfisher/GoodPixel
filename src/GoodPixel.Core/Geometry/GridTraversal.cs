namespace GoodPixel.Core.Geometry;

/// <summary>
/// Supercover grid traversal (Amanatides–Woo): yields every cell a segment passes through, in order, so fast
/// strokes never skip crossed cells. When the segment passes exactly through a cell corner both neighbouring
/// cells are included.
/// </summary>
public static class GridTraversal
{
    public static IEnumerable<GridCell> Cells(Vec2 from, Vec2 to)
    {
        var list = new List<GridCell>();
        Collect(from, to, list);
        return list;
    }

    public static void Collect(Vec2 from, Vec2 to, List<GridCell> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (!from.IsFinite || !to.IsFinite)
        {
            return;
        }

        var x = (int)Math.Floor(from.X);
        var y = (int)Math.Floor(from.Y);
        var endX = (int)Math.Floor(to.X);
        var endY = (int)Math.Floor(to.Y);
        into.Add(new GridCell(x, y));

        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var stepX = Math.Sign(dx);
        var stepY = Math.Sign(dy);
        var tDeltaX = stepX != 0 ? Math.Abs(1.0 / dx) : double.PositiveInfinity;
        var tDeltaY = stepY != 0 ? Math.Abs(1.0 / dy) : double.PositiveInfinity;
        var tMaxX = stepX > 0 ? (x + 1 - from.X) * tDeltaX : stepX < 0 ? (from.X - x) * tDeltaX : double.PositiveInfinity;
        var tMaxY = stepY > 0 ? (y + 1 - from.Y) * tDeltaY : stepY < 0 ? (from.Y - y) * tDeltaY : double.PositiveInfinity;

        // Hard bound protects against pathological input (e.g. enormous coordinates).
        var guard = Math.Abs(endX - x) + Math.Abs(endY - y) + 2;
        const double Epsilon = 1e-12;
        while ((x != endX || y != endY) && guard-- > 0)
        {
            if (Math.Abs(tMaxX - tMaxY) < Epsilon)
            {
                // Corner crossing: include both side cells for a true supercover.
                into.Add(new GridCell(x + stepX, y));
                into.Add(new GridCell(x, y + stepY));
                x += stepX;
                y += stepY;
                tMaxX += tDeltaX;
                tMaxY += tDeltaY;
            }
            else if (tMaxX < tMaxY)
            {
                x += stepX;
                tMaxX += tDeltaX;
            }
            else
            {
                y += stepY;
                tMaxY += tDeltaY;
            }

            into.Add(new GridCell(x, y));
        }
    }
}

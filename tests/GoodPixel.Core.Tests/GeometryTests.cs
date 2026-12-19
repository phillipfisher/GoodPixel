using GoodPixel.Core.Geometry;

namespace GoodPixel.Core.Tests;

public class GeometryTests
{
    [Fact]
    public void Traversal_horizontal_includes_every_cell()
    {
        var cells = GridTraversal.Cells(new Vec2(0.5, 0.5), new Vec2(5.5, 0.5)).ToList();
        Assert.Equal(Enumerable.Range(0, 6).Select(x => new GridCell(x, 0)), cells);
    }

    [Fact]
    public void Traversal_diagonal_through_corners_is_supercover()
    {
        var cells = GridTraversal.Cells(new Vec2(0.5, 0.5), new Vec2(2.5, 2.5)).ToHashSet();
        Assert.Contains(new GridCell(0, 0), cells);
        Assert.Contains(new GridCell(1, 0), cells);
        Assert.Contains(new GridCell(0, 1), cells);
        Assert.Contains(new GridCell(1, 1), cells);
        Assert.Contains(new GridCell(2, 2), cells);
    }

    [Fact]
    public void Traversal_fast_long_stroke_is_connected()
    {
        var cells = GridTraversal.Cells(new Vec2(0.1, 0.2), new Vec2(97.3, 41.9)).ToList();
        Assert.Equal(new GridCell(0, 0), cells[0]);
        Assert.Equal(new GridCell(97, 41), cells[^1]);
        for (var i = 1; i < cells.Count; i++)
        {
            var d = Math.Abs(cells[i].X - cells[i - 1].X) + Math.Abs(cells[i].Y - cells[i - 1].Y);
            Assert.InRange(d, 0, 2);
        }
    }

    [Fact]
    public void Traversal_reverse_direction_and_single_point()
    {
        Assert.Single(GridTraversal.Cells(new Vec2(3.2, 3.7), new Vec2(3.9, 3.1)));
        var cells = GridTraversal.Cells(new Vec2(4.5, 0.5), new Vec2(0.5, 0.5)).ToList();
        Assert.Equal(new GridCell(4, 0), cells[0]);
        Assert.Equal(new GridCell(0, 0), cells[^1]);
        Assert.Equal(5, cells.Count);
    }

    [Fact]
    public void Viewport_fit_and_cell_mapping()
    {
        var v = new Viewport(16, 16) { Padding = 0 };
        v.SetViewSize(160, 320);
        Assert.Equal(10, v.Scale, 6);
        Assert.Equal(new GridCell(0, 0), v.CellAt(new Vec2(80 - 79, 160 - 79)));
        Assert.Null(v.CellAt(new Vec2(1, 1)));
        Assert.Equal(new GridCell(15, 15), v.CellAt(new Vec2(159, 239)));
    }

    [Fact]
    public void Viewport_zoom_about_keeps_focal_point_fixed()
    {
        var v = new Viewport(64, 64) { Padding = 0 };
        v.SetViewSize(640, 640);
        var focal = new Vec2(100, 200);
        var before = v.ViewToImage(focal);
        v.ZoomAbout(focal, 3);
        var after = v.ViewToImage(focal);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
        Assert.Equal(3, v.Zoom, 6);
    }

    [Fact]
    public void Viewport_clamps_zoom_and_pan()
    {
        var v = new Viewport(16, 16) { Padding = 0 };
        v.SetViewSize(160, 160);
        v.ZoomAbout(new Vec2(80, 80), 0.1);
        Assert.Equal(1, v.Zoom);
        v.PanBy(new Vec2(1000, 0));
        Assert.Equal(0.5, v.Center.X, 6);
        v.ZoomAbout(new Vec2(80, 80), 1000);
        Assert.Equal(v.MaxZoom, v.Zoom, 6);
        Assert.Equal(96, v.Scale, 6);
        v.PanBy(new Vec2(100000, 100000));
        Assert.Equal(0, v.ImageToView(new Vec2(0, 0)).X, 6);
    }

    [Fact]
    public void Viewport_restore_sanitizes_values()
    {
        var v = new Viewport(32, 32);
        v.SetViewSize(300, 300);
        v.Restore(double.NaN, new Vec2(double.PositiveInfinity, 0));
        Assert.Equal(1, v.Zoom);
        Assert.Equal(new Vec2(0.5, 0.5), v.Center);
        v.Restore(1e9, new Vec2(-3, 7));
        Assert.Equal(v.MaxZoom, v.Zoom);
        Assert.InRange(v.Center.X, 0, 1);
    }

    [Fact]
    public void Viewport_visible_cells_shrinks_when_zoomed()
    {
        var v = new Viewport(100, 100) { Padding = 0 };
        v.SetViewSize(100, 100);
        Assert.Equal((0, 0, 100, 100), v.VisibleCells());
        v.ZoomAbout(new Vec2(50, 50), 10);
        var (x0, y0, x1, y1) = v.VisibleCells();
        Assert.Equal(10, x1 - x0);
        Assert.Equal(10, y1 - y0);
    }

    [Fact]
    public void FocusOn_zooms_to_cell_size_keeps_cell_visible_and_never_zooms_out()
    {
        var v = new Viewport(64, 64) { Padding = 0 };
        v.SetViewSize(640, 640);
        v.FocusOn(new Vec2(60.5, 3.5), 40);
        Assert.Equal(4, v.Zoom, 6);
        var p = v.ImageToView(new Vec2(60.5, 3.5));
        Assert.InRange(p.X, 0, 640);
        Assert.InRange(p.Y, 0, 640);
        v.FocusOn(new Vec2(32, 32), 40);
        Assert.Equal(new Vec2(320, 320), v.ImageToView(new Vec2(32, 32)));

        v.Restore(8, new Vec2(0.5, 0.5));
        v.FocusOn(new Vec2(10, 10), 40);
        Assert.Equal(8, v.Zoom, 6);
        v.FocusOn(new Vec2(10, 10), 1e6);
        Assert.Equal(v.MaxZoom, v.Zoom, 6);
    }
}

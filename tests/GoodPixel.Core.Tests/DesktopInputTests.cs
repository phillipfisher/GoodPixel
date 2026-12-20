using GoodPixel.Core.Geometry;
using GoodPixel.Core.Input;

namespace GoodPixel.Core.Tests;

public class DesktopInputTests
{
    private static Vec2 P(double x, double y) => new(x, y);

    [Fact]
    public void Left_click_paints_immediately_without_hold_delay()
    {
        var r = new DesktopPointerRouter();
        var down = r.Down(PointerButton.Left, P(10, 10));
        Assert.Equal(GestureEventKind.Tap, Assert.Single(down).Kind);
        var up = r.Up(PointerButton.Left, P(10, 10));
        Assert.Equal(GestureEventKind.PaintEnd, Assert.Single(up).Kind);
        Assert.Equal(DesktopPointerState.Idle, r.State);
    }

    [Fact]
    public void Left_drag_paints_along_the_path()
    {
        var r = new DesktopPointerRouter();
        r.Down(PointerButton.Left, P(0, 0));
        var move = Assert.Single(r.Move(P(30, 5)));
        Assert.Equal(GestureEventKind.PaintMove, move.Kind);
        Assert.Equal(P(0, 0), move.From);
        Assert.Equal(P(30, 5), move.Point);
        Assert.Empty(r.Move(P(30, 5)));
    }

    [Theory]
    [InlineData(PointerButton.Right)]
    [InlineData(PointerButton.Middle)]
    public void Right_or_middle_drag_pans_and_never_paints(PointerButton button)
    {
        var r = new DesktopPointerRouter();
        Assert.Empty(r.Down(button, P(5, 5)));
        var ev = Assert.Single(r.Move(P(15, -5)));
        Assert.Equal(GestureEventKind.Pan, ev.Kind);
        Assert.Equal(P(10, -10), ev.Delta);
        Assert.Empty(r.Up(button, P(15, -5)));
    }

    [Fact]
    public void Second_button_never_competes_with_the_owner()
    {
        var r = new DesktopPointerRouter();
        r.Down(PointerButton.Left, P(0, 0));
        Assert.Empty(r.Down(PointerButton.Right, P(0, 0)));
        Assert.Empty(r.Up(PointerButton.Right, P(0, 0)));
        Assert.Equal(DesktopPointerState.Painting, r.State);
        Assert.Equal(GestureEventKind.PaintMove, Assert.Single(r.Move(P(10, 0))).Kind);
    }

    [Fact]
    public void Wheel_zooms_about_the_cursor_and_is_ignored_while_painting()
    {
        var r = new DesktopPointerRouter();
        var ev = Assert.Single(r.Wheel(P(40, 60), 120));
        Assert.Equal(GestureEventKind.Pinch, ev.Kind);
        Assert.Equal(P(40, 60), ev.Point);
        Assert.Equal(DesktopPointerRouter.ZoomPerNotch, ev.Scale, 6);
        Assert.True(Assert.Single(r.Wheel(P(0, 0), -120)).Scale < 1);

        r.Down(PointerButton.Left, P(0, 0));
        Assert.Empty(r.Wheel(P(0, 0), 120));
    }

    [Fact]
    public void Wheel_step_is_clamped_and_non_finite_input_ignored()
    {
        var r = new DesktopPointerRouter();
        Assert.Equal(2.0, Assert.Single(r.Wheel(P(1, 1), 100000)).Scale);
        Assert.Empty(r.Wheel(P(1, 1), double.NaN));
        Assert.Empty(r.Wheel(P(double.NaN, 1), 120));
        Assert.Empty(r.Down(PointerButton.Left, P(double.PositiveInfinity, 0)));
    }

    [Fact]
    public void Cancel_ends_the_drag()
    {
        var r = new DesktopPointerRouter();
        r.Down(PointerButton.Left, P(0, 0));
        Assert.Equal(GestureEventKind.PaintEnd, Assert.Single(r.Cancel()).Kind);
        Assert.Empty(r.Move(P(50, 50)));
    }

    [Fact]
    public void Wheel_zoom_keeps_the_pixel_under_the_cursor_fixed()
    {
        var vp = new Viewport(64, 64);
        vp.SetViewSize(800, 600);
        vp.ZoomAbout(P(400, 300), 2);
        var cursor = P(250, 180);
        var before = vp.ViewToImage(cursor);
        var r = new DesktopPointerRouter();
        var ev = Assert.Single(r.Wheel(cursor, 240));
        vp.ZoomAbout(ev.Point, ev.Scale);
        var after = vp.ViewToImage(cursor);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
    }

    [Fact]
    public void Right_drag_moves_content_with_the_cursor()
    {
        var vp = new Viewport(64, 64);
        vp.SetViewSize(800, 600);
        vp.ZoomAbout(P(400, 300), 3);
        var cell = vp.CellAt(P(400, 300))!.Value;
        var onScreen = vp.ImageToView(new Vec2(cell.X + 0.5, cell.Y + 0.5));
        var r = new DesktopPointerRouter();
        r.Down(PointerButton.Right, P(100, 100));
        var ev = Assert.Single(r.Move(P(130, 120)));
        vp.PanBy(ev.Delta);
        var moved = vp.ImageToView(new Vec2(cell.X + 0.5, cell.Y + 0.5));
        Assert.Equal(onScreen.X + 30, moved.X, 6);
        Assert.Equal(onScreen.Y + 20, moved.Y, 6);
    }

    [Fact]
    public void Painting_drag_covers_every_cell_between_samples()
    {
        var vp = new Viewport(32, 32);
        vp.SetViewSize(640, 640);
        var r = new DesktopPointerRouter();
        r.Down(PointerButton.Left, P(30, 30));
        var ev = Assert.Single(r.Move(P(300, 30)));
        var cells = new List<GridCell>();
        GridTraversal.Collect(vp.ViewToImage(ev.From), vp.ViewToImage(ev.Point), cells);
        var xs = cells.Select(c => c.X).Distinct().Order().ToArray();
        Assert.Equal(xs, Enumerable.Range(xs[0], xs.Length));
        Assert.True(xs.Length >= 10);
    }

    [Theory]
    [InlineData(1920, 1080, true, true, 440)]
    [InlineData(1920, 1080, false, true, 320)]
    [InlineData(480, 600, true, false, 480)]
    [InlineData(700, 700, true, false, 700)]
    [InlineData(900, 700, true, true, 234)]
    public void Play_layout_adapts_to_window_shape(double w, double h, bool desktop, bool side, double panel)
    {
        var l = PlayLayout.Compute(w, h, desktop);
        Assert.Equal(side, l.Side);
        Assert.Equal(panel, l.PanelWidth, 6);
        Assert.Equal(side ? h : h * 0.4, l.PanelHeight, 6);
    }
}

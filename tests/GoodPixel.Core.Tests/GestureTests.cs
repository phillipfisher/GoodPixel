using GoodPixel.Core.Geometry;
using GoodPixel.Core.Input;

namespace GoodPixel.Core.Tests;

public class GestureTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Quick_tap_emits_tap()
    {
        var g = new GestureRecognizer();
        Assert.Empty(g.Down(1, new Vec2(10, 10), Ms(0)));
        var ev = g.Up(1, new Vec2(12, 11), Ms(100));
        Assert.Single(ev);
        Assert.Equal(GestureEventKind.Tap, ev[0].Kind);
        Assert.Equal(GestureState.Idle, g.State);
    }

    [Fact]
    public void Movement_beyond_slop_pans_and_never_paints()
    {
        var g = new GestureRecognizer();
        g.Down(1, new Vec2(0, 0), Ms(0));
        var ev = g.Move(1, new Vec2(20, 0), Ms(50));
        Assert.Equal(GestureEventKind.Pan, Assert.Single(ev).Kind);
        Assert.Equal(new Vec2(20, 0), ev[0].Delta);
        Assert.Empty(g.Tick(Ms(1000)));
        Assert.Equal(GestureEventKind.Pan, Assert.Single(g.Move(1, new Vec2(25, 5), Ms(1100))).Kind);
        Assert.Empty(g.Up(1, new Vec2(25, 5), Ms(1200)));
    }

    [Fact]
    public void Hold_activates_paint_then_drag_paints_until_release()
    {
        var g = new GestureRecognizer();
        g.Down(1, new Vec2(5, 5), Ms(0));
        Assert.Equal(Ms(250), g.HoldDeadline);
        Assert.Empty(g.Tick(Ms(249)));
        var start = g.Tick(Ms(250));
        Assert.Equal(GestureEventKind.PaintStart, Assert.Single(start).Kind);
        var move = g.Move(1, new Vec2(50, 5), Ms(300));
        Assert.Equal(GestureEventKind.PaintMove, Assert.Single(move).Kind);
        Assert.Equal(new Vec2(5, 5), move[0].From);
        var up = g.Up(1, new Vec2(50, 5), Ms(400));
        Assert.Equal(GestureEventKind.PaintEnd, Assert.Single(up).Kind);
    }

    [Fact]
    public void Hold_detected_lazily_on_move_without_tick()
    {
        var g = new GestureRecognizer();
        g.Down(1, new Vec2(5, 5), Ms(0));
        var ev = g.Move(1, new Vec2(30, 5), Ms(300));
        Assert.Equal([GestureEventKind.PaintStart, GestureEventKind.PaintMove], ev.Select(e => e.Kind));
    }

    [Fact]
    public void Second_finger_cancels_paint_and_pinches_without_marks()
    {
        var g = new GestureRecognizer();
        g.Down(1, new Vec2(0, 0), Ms(0));
        g.Tick(Ms(300));
        var ev = g.Down(2, new Vec2(100, 0), Ms(310));
        Assert.Equal(GestureEventKind.PaintEnd, Assert.Single(ev).Kind);
        Assert.Equal(GestureState.Pinching, g.State);
        var pinch = Assert.Single(g.Move(2, new Vec2(200, 0), Ms(320)));
        Assert.Equal(GestureEventKind.Pinch, pinch.Kind);
        Assert.Equal(2.0, pinch.Scale, 6);
        g.Up(2, new Vec2(200, 0), Ms(330));
        Assert.Equal(GestureState.WaitingForRelease, g.State);
        Assert.Empty(g.Move(1, new Vec2(10, 10), Ms(340)));
        Assert.Empty(g.Up(1, new Vec2(10, 10), Ms(350)));
        Assert.Equal(GestureState.Idle, g.State);
    }

    [Fact]
    public void Two_finger_pending_becomes_pinch_not_tap()
    {
        var g = new GestureRecognizer();
        g.Down(1, new Vec2(0, 0), Ms(0));
        Assert.Empty(g.Down(2, new Vec2(10, 0), Ms(50)));
        Assert.Equal(GestureState.Pinching, g.State);
        Assert.Empty(g.Up(1, new Vec2(0, 0), Ms(60)));
        Assert.Empty(g.Up(2, new Vec2(10, 0), Ms(70)));
    }

    [Fact]
    public void Cancel_ends_paint_and_resets()
    {
        var g = new GestureRecognizer();
        g.Down(1, new Vec2(0, 0), Ms(0));
        g.Tick(Ms(300));
        Assert.Equal(GestureEventKind.PaintEnd, Assert.Single(g.Cancel()).Kind);
        Assert.Equal(GestureState.Idle, g.State);
        Assert.Empty(g.Move(1, new Vec2(5, 5), Ms(400)));
    }

    [Fact]
    public void Non_finite_points_are_ignored()
    {
        var g = new GestureRecognizer();
        Assert.Empty(g.Down(1, new Vec2(double.NaN, 0), Ms(0)));
        Assert.Equal(GestureState.Idle, g.State);
    }

    [Fact]
    public void TapCounter_fires_on_third_quick_tap_of_same_target()
    {
        var c = new GoodPixel.Core.Input.TapCounter(3, TimeSpan.FromMilliseconds(400));
        var t = TimeSpan.Zero;
        Assert.False(c.Register(1, t));
        Assert.False(c.Register(1, t += TimeSpan.FromMilliseconds(200)));
        Assert.True(c.Register(1, t += TimeSpan.FromMilliseconds(200)));
        Assert.False(c.Register(1, t += TimeSpan.FromMilliseconds(100)));

        Assert.False(c.Register(2, t += TimeSpan.FromMilliseconds(100)));
        Assert.False(c.Register(2, t += TimeSpan.FromMilliseconds(500)));
        Assert.False(c.Register(3, t += TimeSpan.FromMilliseconds(100)));
        Assert.False(c.Register(2, t += TimeSpan.FromMilliseconds(100)));
        Assert.False(c.Register(2, t += TimeSpan.FromMilliseconds(100)));
        Assert.True(c.Register(2, t += TimeSpan.FromMilliseconds(100)));
    }
}

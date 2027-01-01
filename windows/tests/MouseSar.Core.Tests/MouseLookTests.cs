using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

/// <summary>鼠标换装: the look of the PC's own system cursor while that moves, stops and clicks.</summary>
public class MouseLookTests
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);
    private TimeSpan _now = TimeSpan.FromSeconds(1);
    private readonly MouseLook _look;
    private int _x = 500, _y = 300;

    public MouseLookTests() => _look = new MouseLook(() => _now);

    private CursorVisual Next(int dx = 0, int dy = 0, bool clicked = false)
    {
        _now += Frame;
        return _look.Frame(_x += dx, _y += dy, CursorStyle.Arrow, clicked);
    }

    private List<CursorVisual> Frames(int count, int dx = 0, int dy = 0) => [.. Enumerable.Range(0, count).Select(_ => Next(dx, dy))];

    [Fact]
    public void A_mouse_at_rest_is_an_independent_cursor_without_a_label()
    {
        var frame = Next();
        Assert.Equal(MouseLook.Look(CursorStyle.Arrow) with { X = 500, Y = 300 }, frame);
        Assert.Null(frame.Label);
        Assert.True(_look.Rests);
    }

    [Fact]
    public void Moving_leaves_a_streak_and_leans_into_the_motion()
    {
        Next();
        var right = Frames(12, dx: 48); // 3 pixels per ms
        Assert.Equal(42, right[^1].BlurX, 1);
        Assert.Equal(0, right[^1].BlurY);
        Assert.True(right[^1].Angle > 20);
        Assert.False(_look.Rests);

        var left = Frames(20, dx: -48);
        Assert.Equal(-42, left[^1].BlurX, 1);
        Assert.True(left[^1].Angle < -20);
    }

    [Fact]
    public void Stopping_ends_the_streak_at_once_and_sways_until_it_rests()
    {
        Next();
        Frames(12, dx: 48);
        var after = Frames(180);
        Assert.Equal((0, 0), (after[3].BlurX, after[3].BlurY));
        Assert.Contains(after, f => f.Angle < -3); // past upright
        Assert.Equal(0, after[^1].Angle);
        Assert.True(_look.Rests);
    }

    [Fact]
    public void Reports_out_of_step_with_the_display_do_not_make_the_streak_flicker()
    {
        // 125 reports a second of 20 pixels at 60 frames a second: two in most frames, three in every twelfth.
        Next();
        var streaks = Enumerable.Range(0, 60).Select(i => Next(dx: i % 12 == 0 ? 60 : 40).BlurX).Skip(10).ToList();
        Assert.True(streaks.Max() < streaks.Min() * 1.35, $"{streaks.Min():0.0} to {streaks.Max():0.0}");
    }

    [Fact]
    public void A_click_dips_and_comes_back()
    {
        Next();
        var frames = new List<CursorVisual> { Next(clicked: true) };
        Assert.False(_look.Rests);
        frames.AddRange(Frames(20));
        Assert.InRange(frames.Min(f => f.Scale), 0.77, 0.80);
        Assert.Equal(1, frames[^1].Scale);
        Assert.True(_look.Rests);
    }

    [Fact]
    public void Starting_after_a_rest_is_a_motion_from_where_it_rested()
    {
        Next();
        _now += TimeSpan.FromSeconds(5); // nothing is drawn meanwhile
        Next(dx: 48);
        Assert.False(_look.Rests);
        Assert.True(Next(dx: 48).BlurX > 40);
    }

    [Fact]
    public void Where_it_went_out_of_sight_is_no_motion()
    {
        Next();
        Frames(5, dx: 48);
        _look.Forget();
        (_x, _y) = (2000, 900);
        Assert.Equal(MouseLook.Look(CursorStyle.Arrow) with { X = 2000, Y = 900 }, Next());
        Assert.True(_look.Rests);
    }
}

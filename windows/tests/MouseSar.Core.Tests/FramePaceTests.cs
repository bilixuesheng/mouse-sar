using MouseSar.Core.Cast;

namespace MouseSar.Core.Tests;

public class FramePaceTests
{
    [Theory]
    [InlineData(60, 60, 60)]
    [InlineData(59.94, 60, 60)]
    [InlineData(75, 60, 75)]
    [InlineData(90, 60, 90)]
    [InlineData(100, 60, 100)] // or only 50
    [InlineData(120, 60, 60)]
    [InlineData(144, 60, 72)]
    [InlineData(165, 60, 55)]
    [InlineData(240, 60, 60)]
    [InlineData(360, 60, 60)]
    [InlineData(60, 30, 30)]
    [InlineData(144, 30, 29)]
    [InlineData(60, 120, 60)]
    [InlineData(32, 60, 60)] // a virtual display that has more than it says
    [InlineData(144, 120, 144)]
    [InlineData(240, 120, 120)]
    [InlineData(0, 60, 60)]
    [InlineData(1, 60, 60)]
    public void Takes_whole_steps_of_the_display(double display, int asked, int rate) => Assert.Equal(rate, new FramePace(display, asked).Rate);

    [Theory]
    [InlineData(60, 60)]
    [InlineData(75, 60)]
    [InlineData(120, 60)]
    [InlineData(144, 60)]
    [InlineData(165, 60)]
    [InlineData(240, 60)]
    [InlineData(360, 60)]
    [InlineData(144, 30)]
    [InlineData(144, 120)]
    public void Something_that_moves_all_the_time_moves_in_equal_steps(int display, int asked)
    {
        var pace = new FramePace(display, asked);
        var random = new Random(1);
        // When each picture appeared, give or take a millisecond.
        var shown = Enumerable.Range(0, 200).Select(i => TimeSpan.FromSeconds(i / (double)display) + TimeSpan.FromMilliseconds(random.NextDouble())).ToList();

        var taken = Taken(pace, shown).SkipLast(1).ToList(); // the last one has none after it

        var step = (int)Math.Round((double)display / pace.Rate);
        Assert.All(taken.Zip(taken.Skip(1)), pair => Assert.Equal(step, pair.Second.Picture - pair.First.Picture));
        Assert.All(taken, t => Assert.Equal(shown[t.Picture], t.At)); // at once: what is taken is never out of date
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void A_display_faster_than_it_says_does_not_double_the_rate(int claimed)
    {
        var shown = Enumerable.Range(0, 128).Select(i => TimeSpan.FromSeconds(i / 64.0)).ToList();

        Assert.InRange(Taken(new FramePace(claimed, 30), shown).Count, 60, 68); // in two seconds
    }

    [Theory]
    [InlineData(64, 30)]
    [InlineData(144, 60)]
    [InlineData(64, 60)]
    public void Nor_does_one_that_misses_refreshes(int display, int asked)
    {
        var pace = new FramePace(display, asked);
        var shown = Enumerable.Range(0, display * 2).Where(i => i % 3 != 2).Select(i => TimeSpan.FromSeconds(i / (double)display)).ToList();

        Assert.InRange(Taken(pace, shown).Count, pace.Rate, pace.Rate * 2 * 1.05); // in two seconds
    }

    [Fact]
    public void The_last_picture_before_the_screen_rests_is_not_left_out()
    {
        var pace = new FramePace(144, 60);
        var (first, second) = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1 + 1 / 144.0));

        var taken = Taken(pace, [first, second]);

        Assert.Equal([0, 1], taken.Select(t => t.Picture));
        Assert.InRange((taken[1].At - first).TotalMilliseconds, 1000 / 144.0 * 2, 1000 / 144.0 * 3);
    }

    /// <summary>What a caster takes: always the newest picture there is once it is due.</summary>
    private static List<(int Picture, TimeSpan At)> Taken(FramePace pace, List<TimeSpan> shown)
    {
        var taken = new List<(int Picture, TimeSpan At)>();
        TimeSpan? before = null;
        for (var i = 0; i < shown.Count; i++)
        {
            var due = pace.Due(before, shown[i]);
            if (i + 1 < shown.Count && due >= shown[i + 1]) continue; // a newer one takes its place first
            taken.Add((i, due));
            before = pace.CountsAs(before, shown[i]);
        }
        return taken;
    }
}

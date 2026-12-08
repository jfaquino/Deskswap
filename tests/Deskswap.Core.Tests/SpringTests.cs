namespace Deskswap.Core.Tests;

/// <summary>The spring that moves the strip's magnification smoothly.</summary>
public class SpringTests
{
    private const double Frame = 1.0 / 60;

    private static (double Value, double Velocity, double Peak) Run(double value, double velocity, double target, double frequency, double damping, double seconds)
    {
        double peak = value;
        for (double t = 0; t < seconds; t += Frame)
        {
            (value, velocity) = Spring.Step(value, velocity, target, frequency, damping, Frame);
            peak = Math.Max(peak, value);
        }

        return (value, velocity, peak);
    }

    [Fact]
    public void It_arrives_at_the_target_and_comes_to_rest()
    {
        var (value, velocity, _) = Run(0, 0, 100, 24, 1, 0.5);

        Assert.True(Spring.IsSettled(value, velocity, 100, 0.5), $"{value} at {velocity}/s");
    }

    [Fact]
    public void Critically_damped_it_never_overshoots()
    {
        var (_, _, peak) = Run(0, 0, 100, 24, 1, 1);

        Assert.True(peak <= 100 + 1e-6, $"peak {peak}");
    }

    [Fact]
    public void Slightly_underdamped_it_overshoots_only_a_little()
    {
        var (_, _, peak) = Run(0, 0, 100, 24, 0.85, 1);

        Assert.InRange(peak, 100, 102);
    }

    [Fact]
    public void Retargeting_keeps_the_velocity_so_motion_bends_instead_of_restarting()
    {
        var (value, velocity, _) = Run(0, 0, 100, 24, 1, 0.08);
        Assert.True(velocity > 0);

        var (next, nextVelocity) = Spring.Step(value, velocity, 200, 24, 1, Frame);

        Assert.True(next > value, "still moving the same way");
        Assert.True(nextVelocity > velocity * 0.5, "no sudden stop");
    }

    [Fact]
    public void A_long_frame_is_split_and_stays_stable()
    {
        var (value, velocity) = Spring.Step(0, 0, 100, 60, 1, 0.5);

        Assert.True(Spring.IsSettled(value, velocity, 100, 0.5), $"{value} at {velocity}/s");
    }

    [Fact]
    public void Eased_out_it_follows_an_exponential_fast_first_then_soft()
    {
        const double frequency = 10;
        double velocity = Spring.EaseOut(0, 0, 100, frequency);
        double value = 0;
        double previousStep = double.MaxValue;
        for (int frame = 1; frame <= 30; frame++)
        {
            double before = value;
            (value, velocity) = Spring.Step(value, velocity, 100, frequency, 1, Frame);
            double expected = 100 * (1 - Math.Exp(-frequency * frame * Frame));
            Assert.InRange(value, expected - 2, expected + 2); // Within 2 % of the exact curve.
            Assert.True(value - before < previousStep + 1e-9, "each frame moves less than the last");
            previousStep = value - before;
        }

        Assert.InRange(value, 98.5, 100 + 1e-6); // Nearly there after five time constants, with no overshoot.
    }

    [Fact]
    public void Easing_out_keeps_a_faster_motion_the_same_way_but_turns_at_once()
    {
        Assert.Equal(500, Spring.EaseOut(0, 500, 10, 10)); // Already faster toward the target.
        Assert.Equal(100, Spring.EaseOut(0, 50, 10, 10)); // Too slow: launched.
        Assert.Equal(-100, Spring.EaseOut(0, 500, -10, 10)); // The other way: launched back.
        Assert.Equal(0, Spring.EaseOut(5, 0, 5, 10)); // Already there.
    }

    [Fact]
    public void Bad_arguments_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.EaseOut(0, 0, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.Step(0, 0, 1, 0, 1, Frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.Step(0, 0, 1, 10, -1, Frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.Step(0, 0, 1, 10, 1, -Frame));
    }
}

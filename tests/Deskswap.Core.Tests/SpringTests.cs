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
    public void Bad_arguments_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.Step(0, 0, 1, 0, 1, Frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.Step(0, 0, 1, 10, -1, Frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spring.Step(0, 0, 1, 10, 1, -Frame));
    }
}

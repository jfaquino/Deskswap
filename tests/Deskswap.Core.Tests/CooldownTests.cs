namespace Deskswap.Core.Tests;

/// <summary>The cooldown that keeps <c>+</c> from adding desktops faster than they can be shown.</summary>
public class CooldownTests
{
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(800);

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void The_first_action_runs_at_once()
    {
        var cooldown = new Cooldown(Period);

        Assert.True(cooldown.TryStart(Ms(5000)));
    }

    [Fact]
    public void Repeats_within_the_period_are_refused()
    {
        var cooldown = new Cooldown(Period);
        cooldown.TryStart(Ms(1000));

        Assert.False(cooldown.TryStart(Ms(1001)));
        Assert.False(cooldown.TryStart(Ms(1799)));
    }

    [Fact]
    public void After_the_period_the_action_runs_again_and_starts_a_new_period()
    {
        var cooldown = new Cooldown(Period);
        cooldown.TryStart(Ms(1000));

        Assert.True(cooldown.TryStart(Ms(1800)));
        Assert.False(cooldown.TryStart(Ms(2000)));
        Assert.True(cooldown.TryStart(Ms(2600)));
    }

    [Fact]
    public void A_refused_attempt_does_not_extend_the_wait()
    {
        var cooldown = new Cooldown(Period);
        cooldown.TryStart(Ms(0));
        cooldown.TryStart(Ms(700));

        Assert.True(cooldown.TryStart(Ms(800)));
    }

    [Fact]
    public void Remaining_counts_down_to_zero()
    {
        var cooldown = new Cooldown(Period);
        Assert.Equal(TimeSpan.Zero, cooldown.Remaining(Ms(0)));

        cooldown.TryStart(Ms(100));

        Assert.Equal(Ms(500), cooldown.Remaining(Ms(400)));
        Assert.Equal(TimeSpan.Zero, cooldown.Remaining(Ms(900)));
        Assert.Equal(TimeSpan.Zero, cooldown.Remaining(Ms(5000)));
    }

    [Fact]
    public void The_period_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Cooldown(TimeSpan.Zero));
    }
}

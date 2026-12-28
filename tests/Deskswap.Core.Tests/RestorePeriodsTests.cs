namespace Deskswap.Core.Tests;

/// <summary>The restore periods the settings window offers (design §5.3).</summary>
public class RestorePeriodsTests
{
    [Fact]
    public void The_default_period_is_offered_once()
    {
        var offered = RestorePeriods.Offered(DeskswapSettings.Default.RestorePeriod);

        Assert.Single(offered, DeskswapSettings.Default.RestorePeriod);
    }

    [Fact]
    public void A_period_set_in_the_file_is_offered_in_its_place()
    {
        var ninetySeconds = TimeSpan.FromSeconds(90);

        var offered = RestorePeriods.Offered(ninetySeconds);

        Assert.Contains(ninetySeconds, offered);
        Assert.Equal(offered.Order(), offered);
    }

    [Fact]
    public void Every_offered_period_can_be_set() =>
        Assert.All(
            RestorePeriods.Offered(DeskswapSettings.Default.RestorePeriod),
            period => Assert.InRange(period, DeskswapSettings.MinRestorePeriod, DeskswapSettings.MaxRestorePeriod));
}

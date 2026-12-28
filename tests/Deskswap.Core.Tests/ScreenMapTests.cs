namespace Deskswap.Core.Tests;

/// <summary>The small map of the monitors in Settings.</summary>
public class ScreenMapTests
{
    [Fact]
    public void Monitors_keep_their_arrangement_and_fill_the_space()
    {
        var map = ScreenMap.Fit([ScreenRect.FromSize(-1920, 0, 1920, 1080), ScreenRect.FromSize(0, 0, 1920, 1080)], 320, 200);

        Assert.Equal([(0, 0, 160, 90), (160, 0, 160, 90)], map);
    }

    [Fact]
    public void Stacked_monitors_are_limited_by_the_height()
    {
        var map = ScreenMap.Fit([ScreenRect.FromSize(0, 0, 2000, 1000), ScreenRect.FromSize(0, 1000, 2000, 1000)], 1000, 100);

        Assert.Equal([(0, 0, 100, 50), (0, 50, 100, 50)], map);
    }

    [Fact]
    public void No_monitors_make_an_empty_map() => Assert.Empty(ScreenMap.Fit([], 100, 100));
}

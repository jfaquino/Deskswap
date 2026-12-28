using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §6.5: the taskbar button that opens the overview.</summary>
public class OverviewButtonTests
{
    [Theory]
    [InlineData(false, false, false, OverviewButtonAction.Toggle)]
    [InlineData(true, false, false, OverviewButtonAction.SayPaused)]
    [InlineData(true, false, true, OverviewButtonAction.SayPaused)]
    [InlineData(false, false, true, OverviewButtonAction.Nothing)]
    [InlineData(false, true, false, OverviewButtonAction.Nothing)]
    [InlineData(true, true, false, OverviewButtonAction.Nothing)]
    public void A_click_does_what_the_state_allows(bool isPaused, bool isSessionEnding, bool isDisplayChanging, OverviewButtonAction expected) =>
        Assert.Equal(expected, OverviewButton.OnClick(isPaused, isSessionEnding, isDisplayChanging));

    [Fact]
    public void Each_taskbar_gets_a_button_when_it_shows_only_its_own_windows() =>
        Assert.Equal([Left, Right], OverviewButton.MonitorsFor(showsOwnWindowsOnly: true, [Left, Right, Left], Right));

    [Fact]
    public void Taskbars_that_show_every_window_share_one_button() =>
        Assert.Equal([Right], OverviewButton.MonitorsFor(showsOwnWindowsOnly: false, [Left, Right], Right));

    [Fact]
    public void The_main_monitor_gets_the_button_while_no_taskbar_is_there() =>
        Assert.Equal([Right], OverviewButton.MonitorsFor(showsOwnWindowsOnly: true, [], Right));
}

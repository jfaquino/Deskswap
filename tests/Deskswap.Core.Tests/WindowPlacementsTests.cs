using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §4: a monitor that is disconnected and comes back gets its windows back where they were.</summary>
public class WindowPlacementsTests
{
    private static readonly WindowPlacement OnLeft = new(new ScreenRect(-1700, 100, -900, 700), WindowShowState.Normal);
    private static readonly WindowPlacement MinimizedOnRight = new(new ScreenRect(0, 100, 800, 700), WindowShowState.Minimized);
    private static readonly WindowPlacement MovedToRight = new(new ScreenRect(0, 100, 800, 700), WindowShowState.Normal);

    [Fact]
    public void A_window_comes_back_where_it_was_when_its_monitor_comes_back()
    {
        var placements = new WindowPlacements();
        placements.Observe([(W(1), Left, OnLeft)]);

        placements.MonitorsChanged([Right]);

        Assert.Equal(1, placements.ParkedCount);
        Assert.Equal(OnLeft, placements.TakeParked(W(1), Left));
        Assert.Null(placements.TakeParked(W(1), Left)); // Taken once.
    }

    [Fact]
    public void What_Windows_does_after_the_monitor_went_away_is_not_noted_over_it()
    {
        var placements = new WindowPlacements();
        placements.Observe([(W(1), Left, OnLeft)]);
        placements.MonitorsChanged([Right]);

        // "Minimize windows when a monitor is disconnected" off: Windows moved it onto the other monitor, visible.
        placements.Observe([(W(1), Right, MovedToRight)]);

        Assert.Equal(OnLeft, placements.TakeParked(W(1), Left));
    }

    [Fact]
    public void A_desktop_that_comes_back_on_another_monitor_moves_its_windows_as_travel_does()
    {
        var placements = new WindowPlacements();
        placements.Observe([(W(1), Left, OnLeft)]);
        placements.MonitorsChanged([Right]);

        Assert.Null(placements.TakeParked(W(1), Third));
        Assert.Equal(0, placements.ParkedCount);
    }

    [Fact]
    public void Windows_on_monitors_still_connected_are_not_kept()
    {
        var placements = new WindowPlacements();
        placements.Observe([(W(1), Left, OnLeft), (W(2), Right, MovedToRight)]);

        placements.MonitorsChanged([Right]);

        Assert.Equal(1, placements.ParkedCount);
        Assert.Null(placements.TakeParked(W(2), Right));
    }

    [Fact]
    public void The_last_place_seen_is_the_one_kept()
    {
        var placements = new WindowPlacements();
        var earlier = OnLeft with { Bounds = OnLeft.Bounds.Offset(50, 50) };
        placements.Observe([(W(1), Left, earlier)]);
        placements.Observe([(W(1), Left, OnLeft)]);

        placements.MonitorsChanged([Right]);

        Assert.Equal(OnLeft, placements.TakeParked(W(1), Left));
    }

    [Fact]
    public void Windows_that_are_gone_are_forgotten_parked_or_not()
    {
        var placements = new WindowPlacements();
        placements.Observe([(W(1), Left, OnLeft), (W(2), Right, MovedToRight)]);
        placements.MonitorsChanged([Right]);

        placements.KeepOnly(new HashSet<WindowId>());
        placements.MonitorsChanged([]);

        Assert.Equal(0, placements.ParkedCount);
        Assert.Null(placements.TakeParked(W(1), Left));
    }

    [Fact]
    public void A_window_no_longer_seen_on_screen_keeps_its_last_place_until_its_monitor_goes()
    {
        // Hidden with its desktop before the monitor went away: it isn't on screen, so it isn't noted again.
        var placements = new WindowPlacements();
        placements.Observe([(W(1), Left, OnLeft)]);
        placements.Observe([]);
        placements.KeepOnly(new HashSet<WindowId> { W(1) });

        placements.MonitorsChanged([Right]);

        Assert.Equal(OnLeft, placements.TakeParked(W(1), Left));
    }

    [Theory]
    [InlineData(WindowShowState.Normal, WindowShowState.Minimized, true, false)] // Windows minimized it: restore.
    [InlineData(WindowShowState.Maximized, WindowShowState.Minimized, true, false)] // Restored maximized.
    [InlineData(WindowShowState.Minimized, WindowShowState.Minimized, false, false)] // It was minimized: stays.
    [InlineData(WindowShowState.Maximized, WindowShowState.Maximized, false, true)] // Moved while maximized.
    [InlineData(WindowShowState.Normal, WindowShowState.Normal, false, false)] // Moved: its position is enough.
    public void Repair_restores_only_what_Windows_minimized(
        WindowShowState before, WindowShowState now, bool unminimize, bool moveMaximized)
    {
        var repair = WindowPlacements.Repair(OnLeft with { State = before }, now);

        Assert.Equal(new PlacementRepair(unminimize, moveMaximized), repair);
    }

    [Fact]
    public void A_window_minimized_from_maximized_counts_as_maximized()
    {
        Assert.True((MinimizedOnRight with { RestoresToMaximized = true }).IsMaximized);
        Assert.False(MinimizedOnRight.IsMaximized);
        Assert.True((OnLeft with { State = WindowShowState.Maximized }).IsMaximized);
    }
}


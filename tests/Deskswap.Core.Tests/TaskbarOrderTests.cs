using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §9: the taskbar buttons' order, so a desktop shown again gets its buttons back in place.</summary>
public class TaskbarOrderTests
{
    private static readonly Func<WindowId, bool> NoShowPending = _ => false;

    [Fact]
    public void New_windows_go_to_the_end_in_the_order_their_processes_started()
    {
        var order = new TaskbarOrder();
        var late = new WindowId(1, 100, ProcessStartTicks: 300);
        var early = new WindowId(2, 200, ProcessStartTicks: 100);
        var sameProcessFirst = new WindowId(3, 200, ProcessStartTicks: 100);

        order.Observe([Seen(late), Seen(early), Seen(sameProcessFirst)], NoShowPending);
        order.Observe([Seen(late), Seen(early), Seen(sameProcessFirst), Seen(W(9))], NoShowPending);

        Assert.Equal([early, sameProcessFirst, late, W(9)], order.Order([W(9), late, sameProcessFirst, early]));
    }

    [Fact]
    public void Windows_Deskswap_hides_and_shows_again_keep_their_place()
    {
        var order = Observed(W(1), W(2), W(3));

        order.SetVisible([W(1), W(2)], visible: false);
        order.Observe([Seen(W(1), visible: false), Seen(W(2), visible: false), Seen(W(3))], NoShowPending);
        order.SetVisible([W(1), W(2)], visible: true);
        order.Observe([Seen(W(1)), Seen(W(2)), Seen(W(3))], NoShowPending); // Long after the shows landed.

        Assert.Equal([W(1), W(2), W(3)], order.Order([W(3), W(2), W(1)]));
    }

    [Fact]
    public void A_show_of_Deskswap_still_in_flight_does_not_move_a_window()
    {
        var order = Observed(W(1), W(2));
        order.Observe([Seen(W(1), visible: false), Seen(W(2))], NoShowPending);

        order.Observe([Seen(W(1)), Seen(W(2))], w => w == W(1));

        Assert.Equal([W(1), W(2)], order.Order([W(2), W(1)]));
    }

    [Fact]
    public void A_hidden_window_its_app_shows_again_goes_to_the_end()
    {
        var order = Observed(W(1), W(2));
        order.Observe([Seen(W(1), visible: false), Seen(W(2))], NoShowPending);

        order.Observe([Seen(W(1)), Seen(W(2))], NoShowPending);

        Assert.Equal([W(2), W(1)], order.Order([W(1), W(2)]));
    }

    [Fact]
    public void A_window_its_app_hid_comes_back_at_the_end()
    {
        var order = Observed(W(1), W(2));
        order.Observe([Seen(W(2))], NoShowPending); // Hidden by its app: no longer followed.
        Assert.Equal(1, order.Count);

        order.Observe([Seen(W(1)), Seen(W(2))], NoShowPending);

        Assert.Equal([W(2), W(1)], order.Order([W(1), W(2)]));
    }

    [Fact]
    public void A_window_moved_to_another_monitor_goes_to_the_end()
    {
        var order = Observed(W(1), W(2));

        order.Observe([Seen(W(1), monitor: Right), Seen(W(2))], NoShowPending);

        Assert.Equal([W(2), W(1)], order.Order([W(1), W(2)]));
    }

    [Fact]
    public void A_window_Deskswap_moves_keeps_its_place()
    {
        var order = Observed(W(1), W(2));

        order.Moved(W(1), Right);
        order.Observe([Seen(W(1), monitor: Right), Seen(W(2))], NoShowPending);

        Assert.Equal([W(1), W(2)], order.Order([W(2), W(1)]));
    }

    [Fact]
    public void A_hidden_window_keeps_the_monitor_it_was_last_seen_on()
    {
        var order = Observed(W(1), W(2));
        order.Observe([Seen(W(1), visible: false, monitor: Right), Seen(W(2))], NoShowPending);
        order.SetVisible([W(1)], visible: true);

        order.Observe([Seen(W(1)), Seen(W(2))], NoShowPending);

        Assert.Equal([W(1), W(2)], order.Order([W(2), W(1)]));
    }

    [Fact]
    public void Windows_shown_in_another_order_go_to_the_end_in_that_order()
    {
        var order = Observed(W(1), W(2), W(3));
        order.SetVisible([W(1), W(2)], visible: false);

        order.Appended([W(2), W(1), W(9)]); // Shown in stacking order; W(9) isn't followed.
        order.Observe([Seen(W(1)), Seen(W(2)), Seen(W(3))], NoShowPending);

        Assert.Equal([W(3), W(2), W(1)], order.Order([W(1), W(2), W(3)]));
    }

    [Fact]
    public void Windows_not_known_yet_come_last_in_the_order_given()
    {
        var order = Observed(W(1), W(2));

        Assert.Equal([W(1), W(2), W(8), W(7)], order.Order([W(8), W(1), W(7), W(2)]));
    }

    [Fact]
    public void A_learned_order_reorders_those_windows_among_their_own_places()
    {
        var order = Observed(W(1), W(2), W(3), W(4), W(5));

        bool changed = order.Learn([W(4), W(2)]); // The user dragged W(4) before W(2) on one taskbar.

        Assert.True(changed);
        Assert.Equal([W(1), W(4), W(3), W(2), W(5)], order.Order([W(1), W(2), W(3), W(4), W(5)]));
    }

    [Fact]
    public void Learning_the_order_already_known_changes_nothing_and_skips_unknown_windows()
    {
        var order = Observed(W(1), W(2));

        Assert.False(order.Learn([W(1), W(9), W(2)]));
        Assert.Equal([W(1), W(2), W(9)], order.Order([W(9), W(2), W(1)]));
    }

    [Fact]
    public void A_learned_order_survives_a_hide_and_show_by_Deskswap()
    {
        var order = Observed(W(1), W(2), W(3));
        order.Learn([W(3), W(1), W(2)]);

        order.SetVisible([W(1), W(2), W(3)], visible: false);
        order.Observe([Seen(W(1), visible: false), Seen(W(2), visible: false), Seen(W(3), visible: false)], NoShowPending);
        order.SetVisible([W(1), W(2), W(3)], visible: true);
        order.Observe([Seen(W(1)), Seen(W(2)), Seen(W(3))], NoShowPending);

        Assert.Equal([W(3), W(1), W(2)], order.Order([W(1), W(2), W(3)]));
    }

    [Fact]
    public void Each_move_to_the_end_is_reported_with_its_reason()
    {
        var order = Observed(W(1), W(2));
        order.Observe([Seen(W(1), visible: false), Seen(W(2))], NoShowPending);

        var moves = order.Observe([Seen(W(1)), Seen(W(2), monitor: Right), Seen(W(3))], NoShowPending);

        Assert.Equal(
            [new(W(1), TaskbarMoveReason.ShownByItsApp), new(W(2), TaskbarMoveReason.OtherMonitor), new TaskbarMove(W(3), TaskbarMoveReason.New)],
            moves);
    }

    [Fact]
    public void Closed_windows_are_forgotten()
    {
        var order = Observed(W(1), W(2), W(3));

        order.Observe([Seen(W(1)), Seen(W(3))], NoShowPending);

        Assert.Equal(2, order.Count);
    }

    private static TaskbarOrder Observed(params WindowId[] windows)
    {
        var order = new TaskbarOrder();
        foreach (var window in windows)
        {
            order.Observe([.. windows.TakeWhile(w => w != window).Select(w => Seen(w)), Seen(window)], NoShowPending);
        }

        return order;
    }

    private static ObservedWindow Seen(WindowId window, bool visible = true, MonitorId? monitor = null) =>
        new(window, monitor ?? Left, visible);
}

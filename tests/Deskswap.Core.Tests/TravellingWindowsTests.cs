using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §12: the windows a swap moves are moved after the switch, and the pool sees them where they go.</summary>
public class TravellingWindowsTests
{
    [Fact]
    public void A_swap_moves_every_window_after_the_switch()
    {
        var pool = Pool(3, Left, Right);
        PlaceWindow(pool, W(1), 1, Left);
        PlaceWindow(pool, W(2), 2, Right);

        var changes = pool.GoTo(Left, 2);

        var (during, after) = TravellingWindows.Split(changes);
        Assert.Empty(during);
        Assert.Equal(changes.Relocations, after);
        Assert.Equal([W(1), W(2)], after.Select(r => r.Window).OrderBy(w => w.Handle));
    }

    [Fact]
    public void A_window_shown_or_hidden_by_the_change_moves_during_the_switch()
    {
        var shown = new WindowRelocation(W(1), Left, Right);
        var hidden = new WindowRelocation(W(2), Left, Right);
        var travelling = new WindowRelocation(W(3), Left, Right);
        var changes = new PoolChanges([W(2)], [shown, hidden, travelling], [W(1)], null, []);

        var (during, after) = TravellingWindows.Split(changes);

        Assert.Equal([shown, hidden], during);
        Assert.Equal([travelling], after);
    }

    [Fact]
    public void A_window_from_an_unknown_place_is_put_back_during_the_switch()
    {
        var comingBack = new WindowRelocation(W(1), null, Right);
        var changes = new PoolChanges([], [comingBack], [], null, []);

        var (during, after) = TravellingWindows.Split(changes);

        Assert.Equal([comingBack], during);
        Assert.Empty(after);
    }

    [Fact]
    public void No_moves_split_into_two_empty_lists()
    {
        var (during, after) = TravellingWindows.Split(PoolChanges.None);

        Assert.Empty(during);
        Assert.Empty(after);
    }

    [Fact]
    public void A_window_still_being_moved_is_seen_where_it_goes()
    {
        IReadOnlyList<ObservedWindow> observed = [new(W(1), Left, true), new(W(2), Left, true), new(W(3), Right, false)];
        var inFlight = new Dictionary<WindowId, MonitorId> { [W(2)] = Right };

        var landed = TravellingWindows.AsLanded(observed, inFlight);

        Assert.Equal([new(W(1), Left, true), new(W(2), Right, true), new(W(3), Right, false)], landed);
    }

    [Fact]
    public void Nothing_in_flight_leaves_the_observation_as_it_is()
    {
        IReadOnlyList<ObservedWindow> observed = [new(W(1), Left, true)];

        Assert.Same(observed, TravellingWindows.AsLanded(observed, new Dictionary<WindowId, MonitorId>()));
        Assert.Same(observed, TravellingWindows.AsLanded(observed, new Dictionary<WindowId, MonitorId> { [W(9)] = Right }));
    }

    [Fact]
    public void The_pool_keeps_a_travelling_window_on_its_desktop_while_its_move_is_in_flight()
    {
        var pool = Pool(3, Left, Right);
        PlaceWindow(pool, W(1), 1, Left);
        PlaceWindow(pool, W(2), 2, Right);
        var swap = pool.GoTo(Left, 2);
        var inFlight = TravellingWindows.Split(swap).AfterSwitch.ToDictionary(r => r.Window, r => r.To);

        // Neither window has moved yet: each is still on the monitor it left.
        IReadOnlyList<ObservedWindow> observed = [new(W(1), Left, true), new(W(2), Right, true)];
        var changes = pool.Reconcile(TravellingWindows.AsLanded(observed, inFlight), ReconcileMode.FollowActivation);

        Assert.Equal(PoolChanges.None, changes);
        Assert.Equal(1, NumberOf(pool, W(1)));
        Assert.Equal(2, NumberOf(pool, W(2)));
        AssertInvariants(pool);
    }

    [Fact]
    public void Seen_where_they_still_are_the_swapped_windows_would_change_desktop()
    {
        var pool = Pool(3, Left, Right);
        PlaceWindow(pool, W(1), 1, Left);
        PlaceWindow(pool, W(2), 2, Right);
        pool.GoTo(Left, 2);

        pool.Reconcile([new(W(1), Left, true), new(W(2), Right, true)], ReconcileMode.FollowActivation);

        Assert.Equal(2, NumberOf(pool, W(1)));
        Assert.Equal(1, NumberOf(pool, W(2)));
    }
}

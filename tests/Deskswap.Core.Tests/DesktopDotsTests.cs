using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>The indicator's row of dots (overview-ux.md §6, design §6.2).</summary>
public class DesktopDotsTests
{
    [Fact]
    public void One_dot_per_desktop_marks_this_monitor_other_monitors_and_hidden()
    {
        var pool = Pool(4);

        Assert.Equal(
            [DesktopDot.ShownHere, DesktopDot.ShownElsewhere, DesktopDot.Hidden, DesktopDot.Hidden],
            DesktopDots.For(pool.GetDesktops(), Left));
        Assert.Equal(
            [DesktopDot.ShownElsewhere, DesktopDot.ShownHere, DesktopDot.Hidden, DesktopDot.Hidden],
            DesktopDots.For(pool.GetDesktops(), Right));
    }

    [Fact]
    public void Dots_follow_a_switch()
    {
        var pool = Pool(4);

        pool.GoTo(Left, 3);

        Assert.Equal(
            [DesktopDot.Hidden, DesktopDot.ShownElsewhere, DesktopDot.ShownHere, DesktopDot.Hidden],
            DesktopDots.For(pool.GetDesktops(), Left));
    }

    [Fact]
    public void Dots_follow_a_swap_between_monitors()
    {
        var pool = Pool(3);

        pool.GoTo(Left, 2); // Shown on the right: the two monitors swap.

        Assert.Equal(
            [DesktopDot.ShownElsewhere, DesktopDot.ShownHere, DesktopDot.Hidden],
            DesktopDots.For(pool.GetDesktops(), Left));
    }

    [Fact]
    public void Dots_follow_add_and_remove()
    {
        var pool = Pool(2);

        pool.AddDesktop(switchTarget: Left);
        Assert.Equal(
            [DesktopDot.Hidden, DesktopDot.ShownElsewhere, DesktopDot.ShownHere],
            DesktopDots.For(pool.GetDesktops(), Left));

        pool.RemoveDesktop(3, Left);
        Assert.Equal(2, DesktopDots.For(pool.GetDesktops(), Left).Count);
        Assert.Single(DesktopDots.For(pool.GetDesktops(), Left), DesktopDot.ShownHere);
    }

    [Fact]
    public void A_single_monitor_has_no_rings()
    {
        var pool = Pool(3, Left);

        Assert.Equal(
            [DesktopDot.ShownHere, DesktopDot.Hidden, DesktopDot.Hidden],
            DesktopDots.For(pool.GetDesktops(), Left));
    }

    [Fact]
    public void A_monitor_that_shows_no_desktop_sees_only_rings_and_faint_dots()
    {
        var pool = Pool(3);

        var dots = DesktopDots.For(pool.GetDesktops(), Third);

        Assert.Equal([DesktopDot.ShownElsewhere, DesktopDot.ShownElsewhere, DesktopDot.Hidden], dots);
    }

    [Fact]
    public void The_maximum_pool_gives_sixteen_dots()
    {
        var pool = Pool(DesktopPool.MaxDesktops);

        var dots = DesktopDots.For(pool.GetDesktops(), Left);

        Assert.Equal(DesktopPool.MaxDesktops, dots.Count);
        Assert.Single(dots, DesktopDot.ShownHere);
        Assert.Single(dots, DesktopDot.ShownElsewhere);
    }

    [Fact]
    public void Dots_are_ordered_by_number_and_capped_at_the_maximum()
    {
        var desktops = Enumerable.Range(1, DesktopPool.MaxDesktops + 2)
            .Reverse()
            .Select(n => new DesktopInfo(new DesktopId(Guid.NewGuid()), n, null, n == 2 ? Left : null, []))
            .ToList();

        var dots = DesktopDots.For(desktops, Left);

        Assert.Equal(DesktopPool.MaxDesktops, dots.Count);
        Assert.Equal(DesktopDot.ShownHere, dots[1]);
        Assert.Equal(1, dots.Count(d => d == DesktopDot.ShownHere));
    }

    [Fact]
    public void No_desktops_give_no_dots_and_null_is_rejected()
    {
        Assert.Empty(DesktopDots.For([], Left));
        Assert.Throws<ArgumentNullException>(() => DesktopDots.For(null!, Left));
    }
}

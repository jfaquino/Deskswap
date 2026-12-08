using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>The slide animation's plan: which monitors slide, and which way (design §6.2, overview-ux.md §7).</summary>
public class DesktopSlidesTests
{
    [Fact]
    public void Going_to_a_higher_desktop_slides_left_on_that_monitor_only()
    {
        var pool = Pool(4);
        var before = pool.GetDesktops();

        pool.GoTo(Left, 3);

        Assert.Equal([new DesktopSlide(Left, SlideDirection.Left)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Going_to_a_lower_desktop_slides_right()
    {
        var pool = Pool(4);
        pool.GoTo(Right, 4);
        var before = pool.GetDesktops();

        pool.GoTo(Right, 3);

        Assert.Equal([new DesktopSlide(Right, SlideDirection.Right)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Next_and_previous_slide_by_desktop_position_even_when_skipping()
    {
        var pool = Pool(4);
        var before = pool.GetDesktops();

        pool.GoToNext(Left); // 1 → 3, skipping 2 (shown on the right).

        Assert.Equal(3, pool.GetShownNumber(Left));
        Assert.Equal([new DesktopSlide(Left, SlideDirection.Left)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));

        before = pool.GetDesktops();
        pool.GoToPrevious(Left); // 3 → 1.

        Assert.Equal([new DesktopSlide(Left, SlideDirection.Right)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void A_swap_slides_both_monitors_in_opposite_directions()
    {
        var pool = Pool(3);
        var before = pool.GetDesktops();

        pool.GoTo(Left, 2); // Shown on the right: the monitors swap.

        Assert.Equal(
            [new DesktopSlide(Right, SlideDirection.Right), new DesktopSlide(Left, SlideDirection.Left)],
            DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Nothing_slides_when_nothing_switched()
    {
        var pool = Pool(3);
        var before = pool.GetDesktops();

        pool.GoTo(Left, 1); // Already shown: indicator only.
        pool.GoToPrevious(Left); // At the start: indicator only.
        pool.GoTo(Left, 9); // Doesn't exist.

        Assert.Empty(DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Turned_off_nothing_slides()
    {
        var pool = Pool(3);
        var before = pool.GetDesktops();

        pool.GoTo(Left, 2);

        Assert.Empty(DesktopSlides.Plan(before, pool.GetDesktops(), enabled: false));
    }

    [Fact]
    public void Moving_a_window_and_following_it_slides_its_monitor()
    {
        var pool = Pool(4);
        var window = W(1);
        Assert.True(pool.AddWindow(window, Left));
        var before = pool.GetDesktops();

        pool.MoveWindowToNext(window); // To desktop 3 (2 is on the right); the monitor follows.

        Assert.Equal([new DesktopSlide(Left, SlideDirection.Left)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Moving_a_window_to_a_desktop_shown_on_another_monitor_slides_nothing()
    {
        var pool = Pool(3);
        var window = W(1);
        Assert.True(pool.AddWindow(window, Left));
        var before = pool.GetDesktops();

        pool.MoveWindowTo(window, 2); // Shown on the right: the window goes there, no monitor switches.

        Assert.Empty(DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Adding_a_desktop_slides_left_to_it()
    {
        var pool = Pool(2);
        pool.GoTo(Left, 1);
        var before = pool.GetDesktops();

        pool.AddDesktop(Left);

        Assert.Equal([new DesktopSlide(Left, SlideDirection.Left)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Removing_the_shown_desktop_slides_toward_the_desktop_that_replaces_it()
    {
        var pool = Pool(4);
        pool.GoTo(Left, 3);
        var before = pool.GetDesktops();

        pool.RemoveDesktop(3, Left); // The previous free desktop (1) takes its place.

        Assert.Equal(1, pool.GetShownNumber(Left));
        Assert.Equal([new DesktopSlide(Left, SlideDirection.Right)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void Removing_a_desktop_compares_numbers_from_before_it_shifted()
    {
        var pool = Pool(4, Left);
        var before = pool.GetDesktops();

        pool.RemoveDesktop(1, Left); // Nothing before it: the next one (2, now 1) takes its place.

        Assert.Equal([new DesktopSlide(Left, SlideDirection.Left)], DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Fact]
    public void A_monitor_connected_in_between_does_not_slide()
    {
        var pool = Pool(3, Left);
        var before = pool.GetDesktops();

        pool.SetMonitors([Left, Right]);

        Assert.Empty(DesktopSlides.Plan(before, pool.GetDesktops(), enabled: true));
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(0, 0)]
    [InlineData(200, 1)]
    [InlineData(500, 1)]
    public void Progress_is_clamped_to_start_and_end(double elapsedMs, double expected) =>
        Assert.Equal(expected, DesktopSlides.Progress(elapsedMs, DesktopSlides.DurationMs), precision: 9);

    [Fact]
    public void Progress_starts_fast_eases_out_and_only_moves_forward()
    {
        double previous = 0;
        for (int ms = 10; ms <= 200; ms += 10)
        {
            double progress = DesktopSlides.Progress(ms, DesktopSlides.DurationMs);
            Assert.True(progress > previous);
            previous = progress;
        }

        Assert.True(DesktopSlides.Progress(100, DesktopSlides.DurationMs) > 0.8, "Most of the way by half time.");
    }

    [Fact]
    public void Progress_without_a_duration_is_done() => Assert.Equal(1, DesktopSlides.Progress(0, 0));
}

using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>The overview's zoom into a chosen desktop and its cross-slide (overview-ux.md §7, §9).</summary>
public class OverviewMotionTests
{
    private const double Precision = 1e-9;

    [Fact]
    public void Choosing_a_hidden_desktop_zooms_only_on_that_monitor()
    {
        var pool = Pool(4);
        var before = pool.GetDesktops();
        var chosen = before.Single(d => d.Number == 3).Id;

        pool.GoTo(Left, 3);

        Assert.Equal([new OverviewZoom(Left, chosen)], OverviewMotion.Zooms(before, pool.GetDesktops()));
    }

    [Fact]
    public void A_swap_zooms_on_both_monitors_into_the_desktop_each_ends_up_showing()
    {
        var pool = Pool(3);
        var before = pool.GetDesktops();
        var first = before.Single(d => d.Number == 1).Id;
        var second = before.Single(d => d.Number == 2).Id;

        pool.GoTo(Left, 2); // Shown on the right: the monitors swap.

        var zooms = OverviewMotion.Zooms(before, pool.GetDesktops());
        Assert.Equal(2, zooms.Count);
        Assert.Contains(new OverviewZoom(Left, second), zooms);
        Assert.Contains(new OverviewZoom(Right, first), zooms);
    }

    [Fact]
    public void Choosing_the_desktop_already_shown_zooms_nowhere()
    {
        var pool = Pool(3);
        var before = pool.GetDesktops();

        pool.GoTo(Left, 1);

        Assert.Empty(OverviewMotion.Zooms(before, pool.GetDesktops()));
    }

    [Fact]
    public void Monitors_that_keep_their_desktop_close_instead_of_zooming()
    {
        var pool = Pool(5, Left, Right, Third);
        var before = pool.GetDesktops();

        pool.GoTo(Right, 5);

        var zooms = OverviewMotion.Zooms(before, pool.GetDesktops());
        Assert.Equal([Right], zooms.Select(z => z.Monitor));
    }

    [Fact]
    public void A_window_in_a_card_lands_where_the_card_draws_it()
    {
        // A 1920×1080 monitor drawn in a 192×108 card at (100, 20).
        var frame = new CardFrame(new MotionRect(100, 20, 192, 108), 100, 20, 0.1);

        var inCard = frame.Place(new ScreenRect(200, 100, 1200, 700));

        Assert.Equal(new MotionRect(120, 30, 100, 60), inCard);
    }

    [Fact]
    public void A_card_that_cannot_be_measured_is_stood_in_for_around_its_center_with_the_monitor_shape()
    {
        var frame = CardFrame.Around(500, 50, 192, 1920, 1080);

        Assert.Equal(new MotionRect(404, -4, 192, 108), frame.Card);
        Assert.Equal(new MotionRect(404, -4, 192, 108), frame.Place(new ScreenRect(0, 0, 1920, 1080)));
    }

    [Fact]
    public void The_zoom_starts_in_the_card_and_ends_exactly_on_the_real_place()
    {
        var inCard = new MotionRect(120, 30, 100, 60);
        var real = new MotionRect(200, 100, 1000, 600);

        Assert.Equal(inCard, OverviewMotion.ZoomStep(inCard, real, 0));
        Assert.Equal(real, OverviewMotion.ZoomStep(inCard, real, OverviewMotion.ZoomMs));
        Assert.Equal(real, OverviewMotion.ZoomStep(inCard, real, OverviewMotion.ZoomMs + 50));
    }

    [Fact]
    public void The_zoom_decelerates()
    {
        var a = new MotionRect(0, 0, 100, 100);
        var b = new MotionRect(1000, 0, 100, 100);

        double first = OverviewMotion.ZoomStep(a, b, 50).X;
        double second = OverviewMotion.ZoomStep(a, b, 100).X - first;
        double last = b.X - OverviewMotion.ZoomStep(a, b, OverviewMotion.ZoomMs - 50).X;

        Assert.True(first > second, "Each step is shorter than the one before.");
        Assert.True(last < first / 10, "It slows almost to a stop.");
    }

    [Fact]
    public void Leaving_tiles_sink_to_095_and_fade_out_in_150_ms()
    {
        var tile = new MotionRect(100, 100, 400, 200);

        var (start, startOpacity) = OverviewMotion.LeaveStep(tile, 0);
        var (end, endOpacity) = OverviewMotion.LeaveStep(tile, OverviewMotion.LeaveMs);

        Assert.Equal(tile, start);
        Assert.Equal(1, startOpacity);
        Assert.Equal(0, endOpacity);
        Assert.Equal(380, end.Width, Precision);
        Assert.Equal(190, end.Height, Precision);
        Assert.Equal(300, end.X + (end.Width / 2), Precision); // About its center.
        Assert.Equal(200, end.Y + (end.Height / 2), Precision);
    }

    [Fact]
    public void Without_animation_effects_leaving_tiles_only_fade()
    {
        var tile = new MotionRect(100, 100, 400, 200);

        var (rect, opacity) = OverviewMotion.LeaveStep(tile, 75, sink: false);

        Assert.Equal(tile, rect);
        Assert.Equal(0.5, opacity, Precision);
    }

    [Theory]
    [InlineData(1, 3, SlideDirection.Left)]
    [InlineData(3, 1, SlideDirection.Right)]
    [InlineData(4, null, SlideDirection.Left)] // A new desktop goes at the end.
    public void The_window_area_cross_slides_toward_the_desktops_position(int from, int? to, SlideDirection expected) =>
        Assert.Equal(expected, OverviewMotion.CrossSlideDirection(from, to));

    [Fact]
    public void Old_tiles_leave_the_way_the_content_moves_and_new_ones_arrive_from_the_other_side()
    {
        Assert.Equal(-1920, OverviewMotion.CrossSlideOffset(SlideDirection.Left, 1920, incoming: false));
        Assert.Equal(1920, OverviewMotion.CrossSlideOffset(SlideDirection.Left, 1920, incoming: true));
        Assert.Equal(1920, OverviewMotion.CrossSlideOffset(SlideDirection.Right, 1920, incoming: false));
        Assert.Equal(-1920, OverviewMotion.CrossSlideOffset(SlideDirection.Right, 1920, incoming: true));
    }

    [Theory]
    [InlineData(100, 900, -899, false)] // One pixel still on the left edge.
    [InlineData(100, 900, -900, true)]
    [InlineData(100, 900, 1819, false)] // One pixel still on the right edge.
    [InlineData(100, 900, 1820, true)]
    [InlineData(100, 900, 0, false)]
    [InlineData(-50, 900, -950, true)] // Its shadow already past the edge before it moved.
    public void A_leaving_tile_has_left_once_nothing_of_it_is_on_the_screen(double left, double right, double moved, bool gone) =>
        Assert.Equal(gone, OverviewMotion.HasLeftScreen(left, right, moved, 1920));

    [Fact]
    public void Leaving_tiles_are_gone_well_before_the_cross_slide_ends()
    {
        // A tile across the middle of a 1920-wide screen, leaving to the left over the whole width: on the decelerate
        // curve it is gone after about a third of the slide; the rest would be frames with nothing to draw.
        double at = Enumerable.Range(0, 301)
            .First(ms => OverviewMotion.HasLeftScreen(480, 1440, -1920 * OverviewMotion.Decelerate(ms / OverviewMotion.CrossSlideMs), 1920));
        Assert.InRange(at, 80, 160);
    }

    [Fact]
    public void Arriving_tiles_start_where_the_first_of_them_reaches_the_screen()
    {
        // From the right (the content moves left): the leftmost tile, at 600, is on screen once less than 1320 px away.
        double lead = OverviewMotion.ArrivalLeadMs([(600, 1200), (1300, 1800)], 1920, 1920);
        Assert.False(OverviewMotion.HasLeftScreen(600, 1200, 1920 * (1 - OverviewMotion.Decelerate(lead / OverviewMotion.CrossSlideMs)), 1920));
        Assert.True(OverviewMotion.HasLeftScreen(600, 1200, 1920 * (1 - OverviewMotion.Decelerate((lead - 1) / OverviewMotion.CrossSlideMs)), 1920));
        Assert.InRange(lead, 1, 50);

        // From the left: the rightmost tile's right edge leads.
        double fromLeft = OverviewMotion.ArrivalLeadMs([(100, 700), (1300, 1800)], -1920, 1920);
        Assert.Equal(OverviewMotion.ArrivalLeadMs([(120, 620)], 1920, 1920), fromLeft);
    }

    [Fact]
    public void Arriving_tiles_already_on_screen_or_none_start_at_once()
    {
        Assert.Equal(0, OverviewMotion.ArrivalLeadMs([], 1920, 1920));
        Assert.Equal(0, OverviewMotion.ArrivalLeadMs([(-10, 1930)], 1920, 1920)); // Wider than the screen: its shadow is on it.
        Assert.Equal(0, OverviewMotion.ArrivalLeadMs([(100, 900)], 0, 1920)); // Not moving.
    }

    [Fact]
    public void Rounding_places_a_preview_on_whole_pixels_never_empty()
    {
        Assert.Equal(new ScreenRect(10, 20, 111, 70), new MotionRect(10.4, 19.6, 100.7, 50.2).Round());
        Assert.Equal(1, new MotionRect(0, 0, 0.2, 0.2).Round().Width);
    }
}

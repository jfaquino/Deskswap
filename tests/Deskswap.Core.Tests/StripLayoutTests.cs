namespace Deskswap.Core.Tests;

/// <summary>Sizing and scrolling of the overview's desktop strip (overview-ux.md §3.1).</summary>
public class StripLayoutTests
{
    private const double Gap = 16;
    private const double MinGap = 8;
    private const double Preferred = 230; // 1080p at 100 %: 130 DIPs tall, 16:9.
    private const double MinWidth = 96;

    private static double Row(int count, StripFit fit) => (count * fit.CardWidth) + ((count - 1) * fit.Gap);

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Few_cards_keep_their_preferred_size(int count)
    {
        var fit = StripLayout.FitCards(count, 1824, Preferred, MinWidth, Gap, MinGap);

        Assert.Equal(new StripFit(Preferred, Gap, false), fit);
    }

    [Theory]
    [InlineData(8, 1824)]
    [InlineData(16, 1824)] // 16 desktops (the limit, no +) on a 1920 DIP monitor.
    [InlineData(17, 2464)] // 16 desktops and + on a 2560 DIP monitor.
    public void Many_cards_shrink_to_fill_the_width_exactly(int count, double available)
    {
        var fit = StripLayout.FitCards(count, available, Preferred, MinWidth, Gap, MinGap);

        Assert.False(fit.Overflows);
        Assert.InRange(fit.CardWidth, MinWidth, Preferred);
        Assert.InRange(fit.Gap, MinGap, Gap);
        Assert.Equal(available, Row(count, fit), 6);
    }

    [Fact]
    public void Gaps_shrink_in_proportion_with_the_cards()
    {
        var fit = StripLayout.FitCards(8, 1824, Preferred, MinWidth, Gap, MinGap);

        Assert.Equal(fit.CardWidth / Preferred, fit.Gap / Gap, 6);
    }

    [Fact]
    public void Gaps_stop_at_their_minimum()
    {
        var fit = StripLayout.FitCards(16, 1824, Preferred, MinWidth, Gap, MinGap);

        Assert.Equal(MinGap, fit.Gap);
        Assert.Equal((1824 - (15 * MinGap)) / 16, fit.CardWidth, 6);
    }

    [Fact]
    public void Past_the_minimum_size_cards_stop_shrinking_and_the_row_overflows()
    {
        // 16 desktops on a 1280 DIP monitor (1920 px at 150 %).
        var fit = StripLayout.FitCards(16, 1184, Preferred, MinWidth, Gap, MinGap);

        Assert.True(fit.Overflows);
        Assert.Equal(MinWidth, fit.CardWidth);
        Assert.Equal(MinGap, fit.Gap);
        Assert.True(Row(16, fit) > 1184);
    }

    [Fact]
    public void A_minimum_above_the_preferred_size_never_enlarges_cards()
    {
        var fit = StripLayout.FitCards(3, 1000, 60, MinWidth, Gap, MinGap);

        Assert.Equal(60, fit.CardWidth);
    }

    [Fact]
    public void Card_fitting_rejects_bad_arguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StripLayout.FitCards(-1, 100, Preferred, MinWidth, Gap, MinGap));
        Assert.Throws<ArgumentOutOfRangeException>(() => StripLayout.FitCards(2, 100, 0, MinWidth, Gap, MinGap));
        Assert.Throws<ArgumentOutOfRangeException>(() => StripLayout.FitCards(2, 100, Preferred, MinWidth, MinGap, Gap));
    }

    [Fact]
    public void Names_that_fit_keep_their_width()
    {
        double[] natural = [90, 120, 60];

        Assert.Equal(natural, StripLayout.FitPills(natural, 1000, 8, 56));
    }

    [Fact]
    public void The_longest_names_are_shortened_first_to_a_common_width()
    {
        double[] natural = [60, 200, 300, 80];

        var widths = StripLayout.FitPills(natural, 500, 10, 40);

        // 470 of room: 60 and 80 keep theirs, the other two share 330.
        Assert.Equal([60, 165, 165, 80], widths);
    }

    [Fact]
    public void Names_are_not_cut_below_the_minimum()
    {
        double[] natural = [100, 100, 100];

        var widths = StripLayout.FitPills(natural, 100, 8, 56);

        Assert.All(widths, w => Assert.Equal(56, w));
    }

    [Fact]
    public void Scroll_offsets_stay_within_the_row()
    {
        Assert.Equal(0, StripLayout.ClampScroll(-30, 2000, 1500));
        Assert.Equal(500, StripLayout.ClampScroll(900, 2000, 1500));
        Assert.Equal(0, StripLayout.ClampScroll(100, 1200, 1500));
        Assert.Equal(0, StripLayout.MaxScroll(1200, 1500));
    }

    [Fact]
    public void Showing_an_item_scrolls_as_little_as_needed()
    {
        // Viewport 1000 over a 3000 row, inset 48.
        Assert.Equal(500, StripLayout.ScrollToShow(500, 700, 100, 1000, 3000, 48)); // already in view
        Assert.Equal(252, StripLayout.ScrollToShow(500, 300, 100, 1000, 3000, 48)); // to its left
        Assert.Equal(848, StripLayout.ScrollToShow(500, 1700, 100, 1000, 3000, 48)); // to its right
        Assert.Equal(2000, StripLayout.ScrollToShow(0, 2900, 52, 1000, 3000, 48)); // never past the end
    }

    [Fact]
    public void Centering_an_item_is_limited_by_the_row()
    {
        Assert.Equal(1050, StripLayout.ScrollToCenter(1500, 100, 1000, 3000));
        Assert.Equal(0, StripLayout.ScrollToCenter(48, 100, 1000, 3000));
        Assert.Equal(2000, StripLayout.ScrollToCenter(2852, 100, 1000, 3000));
    }

    [Fact]
    public void Dragging_near_an_edge_scrolls_faster_the_closer_it_gets()
    {
        Assert.Equal(0, StripLayout.EdgeScrollSpeed(500, 1000, 80, 1000));

        double nearLeft = StripLayout.EdgeScrollSpeed(70, 1000, 80, 1000);
        double atLeft = StripLayout.EdgeScrollSpeed(0, 1000, 80, 1000);
        Assert.True(nearLeft < 0 && atLeft < nearLeft);
        Assert.Equal(-1000, atLeft, 6);

        double nearRight = StripLayout.EdgeScrollSpeed(930, 1000, 80, 1000);
        Assert.True(nearRight > 0);
        Assert.Equal(1000, StripLayout.EdgeScrollSpeed(1000, 1000, 80, 1000), 6);
    }

    [Fact]
    public void A_viewport_too_narrow_for_two_edge_zones_never_auto_scrolls()
    {
        Assert.Equal(0, StripLayout.EdgeScrollSpeed(10, 150, 80, 1000));
    }
}

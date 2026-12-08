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
    private const double MaxMagnification = 1.6;
    private const double Radius = 2.5;
    private const double MagnifiedMin = 56;

    private static StripFit FitMagnified(int count, double available, double preferred = Preferred) =>
        StripLayout.FitMagnified(count, available, preferred, MagnifiedMin, Gap, MinGap, MaxMagnification, Radius);

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void Cards_that_fit_at_their_preferred_size_are_not_magnified(int count)
    {
        var fit = FitMagnified(count, 1824);

        Assert.Equal(1, fit.Magnification);
        Assert.False(fit.Overflows);
    }

    [Theory]
    [InlineData(16, 1824, Preferred)] // 1080p at 100 %.
    [InlineData(17, 1824, Preferred)]
    [InlineData(16, 1184, 153.6)] // 1080p at 150 %: 1280 DIPs wide, 720 tall.
    public void Many_cards_rest_small_and_magnify_without_running_past_the_monitor(int count, double available, double preferred)
    {
        var fit = FitMagnified(count, available, preferred);

        Assert.False(fit.Overflows);
        Assert.True(fit.Magnification >= StripLayout.MinMagnification, $"magnification {fit.Magnification}");
        Assert.True(fit.CardWidth * fit.Magnification <= preferred + 1e-6, "a magnified card never exceeds the preferred size");
        double row = (count * fit.CardWidth) + ((count - 1) * fit.Gap);
        double growth = StripLayout.MagnifiedGrowth(count, fit.CardWidth, fit.Gap, fit.Magnification, Radius);
        Assert.True(row + growth <= available + 1e-6, $"{row} + {growth} > {available}");
        Assert.InRange(fit.CardWidth, MagnifiedMin, preferred);
    }

    private static StripFit FitStepped(int count, double available, double maxMagnification = MaxMagnification) =>
        StripLayout.FitStepped(count, 16, available, Preferred, maxMagnification > 1 ? MagnifiedMin : MinWidth, Gap, MinGap, maxMagnification, Radius);

    [Fact]
    public void Stepped_cards_change_size_only_three_times_and_only_downward()
    {
        var widths = Enumerable.Range(1, 16).Select(n => FitStepped(n, 1752).CardWidth).ToList(); // 1080p at 100 %.

        Assert.Equal(Preferred, widths[0]);
        Assert.True(widths.Zip(widths.Skip(1)).All(p => p.Second <= p.First), string.Join(", ", widths));
        Assert.Equal(4, widths.Distinct().Count());
    }

    [Fact]
    public void Steps_are_even_no_bigger_than_the_largest_allowed_and_end_at_the_size_that_fits_the_most()
    {
        var widths = Enumerable.Range(1, 16).Select(n => FitStepped(n, 1752).CardWidth).Distinct().ToList();
        var most = FitMagnified(16, 1752);

        Assert.Equal(most.CardWidth, widths[^1]);
        Assert.Equal(widths[1] / widths[0], widths[2] / widths[1], 6);
        Assert.True(widths[1] / widths[0] >= StripLayout.MinStepRatio);
    }

    [Fact]
    public void When_the_most_cards_nearly_fit_there_is_no_step_in_between()
    {
        // Wide enough that 16 cards fit at more than 70 % of the preferred size: one step, straight to it.
        var widths = Enumerable.Range(1, 16).Select(n => FitStepped(n, 3400).CardWidth).Distinct().ToList();

        Assert.Equal(2, widths.Count);
    }

    [Theory]
    [InlineData(1752)]
    [InlineData(1112)]
    public void Every_stepped_row_fits_magnified(double available)
    {
        for (int count = 2; count <= 16; count++)
        {
            var fit = FitStepped(count, available);
            double row = (count * fit.CardWidth) + ((count - 1) * fit.Gap);
            double growth = fit.Magnification > 1 ? StripLayout.MagnifiedGrowth(count, fit.CardWidth, fit.Gap, fit.Magnification, Radius) : 0;

            Assert.False(fit.Overflows);
            Assert.True(row + growth <= available + 0.5, $"{count}: {row} + {growth} > {available}");
            Assert.True(fit.CardWidth * fit.Magnification <= Preferred + 1e-6);
        }
    }

    [Fact]
    public void Stepped_cards_overflow_only_when_this_many_do_not_fit_at_the_last_step()
    {
        var few = FitStepped(4, 700, 1);
        var many = FitStepped(16, 700, 1);

        Assert.False(few.Overflows);
        Assert.True(many.Overflows);
        Assert.Equal(1, many.Magnification);
    }

    [Fact]
    public void Magnification_off_fits_like_plain_cards()
    {
        var fit = StripLayout.FitMagnified(16, 1184, Preferred, MinWidth, Gap, MinGap, 1, Radius);

        Assert.Equal(StripLayout.FitCards(16, 1184, Preferred, MinWidth, Gap, MinGap), fit);
    }

    [Fact]
    public void Too_little_room_even_for_small_cards_scrolls_without_magnifying()
    {
        var fit = FitMagnified(16, 700);

        Assert.True(fit.Overflows);
        Assert.Equal(1, fit.Magnification);
        Assert.Equal(MagnifiedMin, fit.CardWidth);
    }

    [Fact]
    public void Far_from_the_pointer_the_row_rests()
    {
        var slots = StripLayout.Magnify(16, 100, 80, 8, 2.2, Radius, focus: -1000, minLeft: 48, maxRight: 1872);

        for (int i = 0; i < slots.Count; i++)
        {
            Assert.Equal(new StripSlot(100 + (i * 88), 80), slots[i]);
        }
    }

    [Fact]
    public void A_magnification_of_one_gives_the_resting_row()
    {
        var slots = StripLayout.Magnify(4, 300, 80, 8, 1, Radius, focus: 400, minLeft: 0, maxRight: 2000);

        Assert.Equal([new(300, 80), new(388, 80), new(476, 80), new(564, 80)], slots);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(15)]
    public void The_card_under_the_pointer_grows_most_and_stays_under_the_pointer(int pointed)
    {
        const double origin = 200;
        const double width = 80;
        const double gap = 8;
        double focus = origin + (pointed * (width + gap)) + (width / 2);

        var slots = StripLayout.Magnify(16, origin, width, gap, 2.2, Radius, focus, minLeft: 48, maxRight: 1872);

        Assert.Equal(width * 2.2, slots[pointed].Width, 6);
        Assert.All(slots, s => Assert.True(s.Width <= slots[pointed].Width + 1e-9));
        Assert.InRange(focus, slots[pointed].Left, slots[pointed].Right);
    }

    [Fact]
    public void Magnified_cards_never_overlap_and_shrink_smoothly_away_from_the_pointer()
    {
        var slots = StripLayout.Magnify(16, 200, 80, 8, 2.2, Radius, focus: 200 + (7 * 88) + 40, minLeft: 48, maxRight: 1872);

        for (int i = 1; i < slots.Count; i++)
        {
            Assert.Equal(slots[i - 1].Right + 8, slots[i].Left, 6);
        }

        for (int i = 8; i < slots.Count; i++)
        {
            Assert.True(slots[i].Width <= slots[i - 1].Width + 1e-9);
        }

        Assert.Equal(80, slots[0].Width, 6);
        Assert.Equal(80, slots[15].Width, 6);
    }

    [Fact]
    public void The_magnified_row_is_kept_inside_its_bounds()
    {
        // Pointing at the last card of a row that ends at the right bound: the row grows to the left instead.
        double origin = 1872 - ((16 * 80) + (15 * 8));
        var slots = StripLayout.Magnify(16, origin, 80, 8, 2.2, Radius, focus: 1872 - 40, minLeft: 48, maxRight: 1872);

        Assert.True(slots[0].Left >= 48 - 1e-9);
        Assert.True(slots[15].Right <= 1872 + 1e-9);
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(240)]
    [InlineData(500)]
    [InlineData(887)]
    [InlineData(5000)]
    public void Evenly_spaced_places_give_the_same_row_as_the_even_overload(double focus)
    {
        StripSlot[] resting = [.. Enumerable.Range(0, 12).Select(i => new StripSlot(200 + (i * 88.0), 80))];

        var even = StripLayout.Magnify(12, 200, 80, 8, 2.2, Radius, focus, minLeft: 48, maxRight: 1872);
        var placed = StripLayout.Magnify(resting, 88, 2.2, Radius, focus, minLeft: 48, maxRight: 1872);

        for (int i = 0; i < even.Count; i++)
        {
            Assert.Equal(even[i].Left, placed[i].Left, 9);
            Assert.Equal(even[i].Width, placed[i].Width, 9);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(50)]
    public void A_card_shrinking_away_keeps_the_spaces_and_the_point_under_the_pointer(double shrinking)
    {
        // The fifth card was removed and is shrinking away (with the gap after it): the cards after it close up.
        const double width = 80;
        const double gap = 8;
        double hole = shrinking / width * (width + gap);
        StripSlot[] resting =
        [
            new(200, width), new(288, width), new(376, width), new(464, width), new(552, shrinking),
            new(552 + hole, width), new(640 + hole, width), new(728 + hole, width),
        ];

        foreach (double focus in (double[])[300, 520, 560, 600])
        {
            var slots = StripLayout.Magnify(resting, width + gap, 2.2, Radius, focus, minLeft: 48, maxRight: 1872);

            for (int i = 1; i < slots.Count; i++)
            {
                Assert.Equal(resting[i].Left - resting[i - 1].Right, slots[i].Left - slots[i - 1].Right, 6);
            }

            Assert.All(slots, s => Assert.True(double.IsFinite(s.Left) && s.Width >= 0));
            if (Array.FindLastIndex(resting, s => s.Left <= focus) is var under and >= 0 && focus < resting[under].Right)
            {
                Assert.InRange(focus, slots[under].Left, slots[under].Right); // The card under the pointer stays under it.
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void A_focus_on_a_cards_center_grows_that_card_around_it(int pointed)
    {
        double focus = 200 + (pointed * 106.5) + 49;

        var slots = StripLayout.Magnify(10, 200, 98, 8.5, 1.6, Radius, focus, minLeft: 48, maxRight: 1416);

        Assert.Equal(focus, slots[pointed].Left + (slots[pointed].Width / 2), 6);
    }

    [Theory]
    [InlineData(2, 3, 1.6)]
    [InlineData(3, 2, 1.6)]
    [InlineData(0, 1, 1.6)]
    [InlineData(8, 9, 1.6)]
    [InlineData(1, 7, 1.6)]
    [InlineData(4, 5, 2.2)]
    [InlineData(0, 9, 2.2)]
    public void A_focus_gliding_between_cards_moves_every_card_one_way(int from, int to, double magnification)
    {
        // The strip glides magnification's focus from card to card; an edge that stopped or turned back on the way, even
        // for a frame, made the cards look like they flickered (overview-ux.md §3.1).
        const double origin = 200;
        const double width = 98;
        const double pitch = 106.5;
        double start = origin + (from * pitch) + (width / 2);
        double end = origin + (to * pitch) + (width / 2);
        var rows = Enumerable.Range(0, 401)
            .Select(step => StripLayout.Magnify(10, origin, width, pitch - width, magnification, Radius, start + ((end - start) * step / 400.0), minLeft: 0, maxRight: 2400))
            .ToList();

        for (int card = 0; card < 10; card++)
        {
            foreach (Func<StripSlot, double> edge in (Func<StripSlot, double>[])[s => s.Left, s => s.Right])
            {
                double[] places = [.. rows.Select(r => edge(r[card]))];
                double way = Math.Sign(places[^1] - places[0]);
                for (int i = 1; i < places.Length; i++)
                {
                    Assert.True((places[i] - places[i - 1]) * way >= -1e-9, $"card {card} turned back at step {i}");
                }
            }
        }
    }

    [Fact]
    public void Cards_beyond_the_magnified_ones_stay_still_as_the_focus_glides()
    {
        const double origin = 300; // Room on both sides: the row is never held in by its bounds here.
        const double pitch = 88;
        var first = StripLayout.Magnify(16, origin, 80, 8, 2.2, Radius, origin + (7 * pitch) + 40, minLeft: 0, maxRight: 2400);

        for (int step = 1; step <= 50; step++)
        {
            double focus = origin + (7 * pitch) + 40 + (pitch * step / 50.0);
            var slots = StripLayout.Magnify(16, origin, 80, 8, 2.2, Radius, focus, minLeft: 0, maxRight: 2400);

            foreach (int card in (int[])[0, 1, 2, 3, 13, 14, 15])
            {
                Assert.Equal(first[card].Left, slots[card].Left, 6);
            }
        }
    }

    [Fact]
    public void Growth_is_largest_with_the_pointer_inside_the_row()
    {
        double growth = StripLayout.MagnifiedGrowth(16, 80, 8, 2.2, Radius);
        double single = StripLayout.MagnifiedGrowth(1, 80, 8, 2.2, Radius);

        Assert.Equal(80 * 1.2, single, 6);
        Assert.True(growth > single);
        Assert.Equal(0, StripLayout.MagnifiedGrowth(16, 80, 8, 1, Radius));
    }
}

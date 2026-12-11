namespace Deskswap.Core.Tests;

/// <summary>Telling a window that hasn't drawn since it was shown from its earlier picture (design §6.2).</summary>
public class WindowDetailTests
{
    private const int Size = 160;
    private const uint Dark = 0xFF353535;

    [Fact]
    public void A_flat_picture_has_no_detail()
    {
        var detail = Measure(Picture((_, _) => Dark));

        Assert.Equal(0, detail.Count);
        Assert.Equal((Size, Size), (detail.Width, detail.Height));
    }

    [Fact]
    public void A_busy_picture_has_detail_in_every_cell()
    {
        Assert.Equal(64, Measure(Busy()).Count);
    }

    [Fact]
    public void Only_the_cells_with_something_in_them_have_detail()
    {
        // A dark page with one thing drawn in its top left cell.
        var detail = Measure(Picture((x, y) => x < 20 && y < 20 && (x + y) % 2 == 0 ? 0xFFFFFFFF : Dark));

        Assert.Equal(1UL, detail.Cells);
    }

    [Fact]
    public void Shades_too_close_to_tell_apart_are_flat()
    {
        Assert.Equal(0, Measure(Picture((x, _) => x % 2 == 0 ? Dark : Dark + 0x050505)).Count);
    }

    [Fact]
    public void A_window_shown_as_its_plain_background_looks_undrawn()
    {
        Assert.True(WindowDetail.LooksUndrawn(Measure(Busy()), Measure(Picture((_, _) => 0xFFFFFFFF))));
    }

    [Fact]
    public void A_window_with_only_its_title_bar_drawn_looks_undrawn()
    {
        var titleBarOnly = Picture((x, y) => y < 20 && x % 2 == 0 ? 0xFFFFFFFF : Dark);

        Assert.True(WindowDetail.LooksUndrawn(Measure(Busy()), Measure(titleBarOnly)));
    }

    [Fact]
    public void A_drawn_window_whose_content_changed_does_not()
    {
        // A video: every cell still holds detail, just different.
        var later = Picture((x, y) => ((x / 3) + y) % 2 == 0 ? 0xFF102030u : 0xFFC0A080u);

        Assert.False(WindowDetail.LooksUndrawn(Measure(Busy()), Measure(later)));
    }

    [Fact]
    public void A_window_that_was_almost_empty_before_does_not()
    {
        // Three things drawn on a dark page before, gone now: too little to tell from a window that changed.
        var before = Picture((x, y) => y < 20 && x < 60 && (x + y) % 2 == 0 ? 0xFFFFFFFF : Dark);

        Assert.Equal(3, Measure(before).Count);
        Assert.False(WindowDetail.LooksUndrawn(Measure(before), Measure(Picture((_, _) => Dark))));
    }

    [Fact]
    public void A_little_gone_flat_out_of_much_is_a_change_not_an_undrawn_window()
    {
        // A busy window where a quarter of it went flat (a panel closed).
        var later = Picture((x, y) => y < Size / 4 ? Dark : Busy()[(y * Size) + x]);

        Assert.False(WindowDetail.LooksUndrawn(Measure(Busy()), Measure(later)));
    }

    [Fact]
    public void Pictures_of_different_shapes_are_not_compared()
    {
        var wide = WindowDetail.Measure(Busy(), Size, new ScreenRect(0, 0, Size, Size / 2));

        Assert.False(WindowDetail.LooksUndrawn(wide, Measure(Picture((_, _) => Dark))));
    }

    [Fact]
    public void A_picture_scaled_down_compares_with_the_full_size_one()
    {
        // The earlier picture is card-sized, the new desktop's full size: same shape, other size.
        var small = WindowDetail.Measure(Busy(), Size, new ScreenRect(0, 0, Size / 2, Size / 2));

        Assert.True(WindowDetail.LooksUndrawn(small, Measure(Picture((_, _) => Dark))));
    }

    [Fact]
    public void Thin_text_measured_at_full_size_looked_undrawn_beside_its_card_picture()
    {
        // A drawn page of thin text, and its card picture (smoothly scaled down, as Deskswap keeps it): at full size the
        // points measured fall between the lines and see a plain page; the card picture's blur has the lines everywhere.
        var page = TextPage();
        var card = ScaleDown(page, PageSize, PageFactor);
        var before = WindowDetail.Measure(card, PageSize / PageFactor, new ScreenRect(0, 0, PageSize / PageFactor, PageSize / PageFactor));
        var fullSize = WindowDetail.Measure(page, PageSize, new ScreenRect(0, 0, PageSize, PageSize));

        Assert.Equal(64, before.Count);
        Assert.Equal(0, fullSize.Count);
        Assert.True(WindowDetail.LooksUndrawn(before, fullSize)); // The false positive (#36).
    }

    [Fact]
    public void Measured_at_the_card_pictures_size_a_drawn_page_of_thin_text_is_drawn()
    {
        var page = TextPage();
        int small = PageSize / PageFactor;
        var before = WindowDetail.Measure(ScaleDown(page, PageSize, PageFactor), small, new ScreenRect(0, 0, small, small));
        var now = WindowDetail.Measure(page, PageSize, new ScreenRect(0, 0, PageSize, PageSize), before.Width, before.Height);

        Assert.Equal(before.Cells, now.Cells);
        Assert.Equal((PageSize, PageSize), (now.Width, now.Height)); // Its own size, for the shape check.
        Assert.False(WindowDetail.LooksUndrawn(before, now));
    }

    [Fact]
    public void Measured_at_the_card_pictures_size_an_undrawn_window_still_looks_undrawn()
    {
        var page = TextPage();
        int small = PageSize / PageFactor;
        var before = WindowDetail.Measure(ScaleDown(page, PageSize, PageFactor), small, new ScreenRect(0, 0, small, small));
        var blank = new uint[PageSize * PageSize];
        Array.Fill(blank, 0xFFFFFFFFu);
        var titleBarOnly = (uint[])blank.Clone();
        for (int x = 0; x < PageSize; x += 2)
        {
            for (int y = 0; y < 30; y++)
            {
                titleBarOnly[(y * PageSize) + x] = Dark;
            }
        }

        var area = new ScreenRect(0, 0, PageSize, PageSize);
        Assert.True(WindowDetail.LooksUndrawn(before, WindowDetail.Measure(blank, PageSize, area, small, small)));
        Assert.True(WindowDetail.LooksUndrawn(before, WindowDetail.Measure(titleBarOnly, PageSize, area, small, small)));
    }

    [Fact]
    public void Measured_at_its_own_size_or_larger_a_picture_is_measured_point_by_point()
    {
        var area = new ScreenRect(10, 20, 130, 120);
        var plain = WindowDetail.Measure(Busy(), Size, area);

        Assert.Equal(plain, WindowDetail.Measure(Busy(), Size, area, area.Width, area.Height));
        Assert.Equal(plain, WindowDetail.Measure(Busy(), Size, area, 4000, 4000));
        Assert.Equal(0, WindowDetail.Measure(Busy(), Size, area, 20, 20).Count); // Too small to tell at that size.
    }

    [Fact]
    public void A_picture_too_small_to_tell_has_no_detail_and_is_never_undrawn()
    {
        var tiny = WindowDetail.Measure(Busy(), Size, new ScreenRect(0, 0, 20, 20));

        Assert.Equal(0, tiny.Count);
        Assert.False(WindowDetail.LooksUndrawn(tiny, tiny));
        Assert.False(WindowDetail.LooksUndrawn(default, default));
    }

    [Fact]
    public void An_area_outside_the_picture_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowDetail.Measure(Busy(), Size, new ScreenRect(0, 0, Size + 1, Size)));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowDetail.Measure(Busy(), Size, new ScreenRect(0, 0, Size, Size + 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowDetail.Measure(Busy(), Size, new ScreenRect(-1, 0, Size, Size)));
    }

    /// <summary>A full-size page, as a maximized window's on screen.</summary>
    private const int PageSize = 960;

    /// <summary>How much smaller its card picture is.</summary>
    private const int PageFactor = 8;

    private static WindowDetail Measure(uint[] picture) => WindowDetail.Measure(picture, Size, new ScreenRect(0, 0, Size, Size));

    /// <summary>A white page with lines of thin dark text: one-pixel strokes every 16 rows, as a terminal or a plain editor shows.</summary>
    private static uint[] TextPage()
    {
        var pixels = new uint[PageSize * PageSize];
        for (int y = 0; y < PageSize; y++)
        {
            for (int x = 0; x < PageSize; x++)
            {
                pixels[(y * PageSize) + x] = y % 16 == 5 && x % 5 != 0 ? Dark : 0xFFFFFFFFu;
            }
        }

        return pixels;
    }

    /// <summary>A smaller copy, each pixel the average of a block of the picture's, as a smooth downscale makes.</summary>
    private static uint[] ScaleDown(uint[] pixels, int size, int factor)
    {
        int small = size / factor;
        var result = new uint[small * small];
        for (int y = 0; y < small; y++)
        {
            for (int x = 0; x < small; x++)
            {
                long r = 0, g = 0, b = 0;
                for (int dy = 0; dy < factor; dy++)
                {
                    for (int dx = 0; dx < factor; dx++)
                    {
                        uint p = pixels[(((y * factor) + dy) * size) + (x * factor) + dx];
                        r += (p >> 16) & 0xFF;
                        g += (p >> 8) & 0xFF;
                        b += p & 0xFF;
                    }
                }

                int n = factor * factor;
                result[(y * small) + x] = 0xFF000000u | ((uint)(r / n) << 16) | ((uint)(g / n) << 8) | (uint)(b / n);
            }
        }

        return result;
    }

    private static uint[] Busy() => Picture((x, y) => (x + y) % 2 == 0 ? 0xFFFFFFFF : Dark);

    private static uint[] Picture(Func<int, int, uint> color)
    {
        var pixels = new uint[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                pixels[(y * Size) + x] = color(x, y);
            }
        }

        return pixels;
    }
}

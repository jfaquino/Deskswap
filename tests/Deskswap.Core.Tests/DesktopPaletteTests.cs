namespace Deskswap.Core.Tests;

/// <summary>The colors desktops are known by (docs/design-language.md).</summary>
public class DesktopPaletteTests
{
    private static readonly Rgb DarkCard = new(0x24, 0x22, 0x29);
    private static readonly Rgb LightCard = new(0xFF, 0xFF, 0xFF);
    private static readonly Rgb DarkInk = new(0x1B, 0x1A, 0x1F);

    [Fact]
    public void Colors_differ_until_they_repeat()
    {
        foreach (bool onDark in new[] { true, false })
        {
            var colors = Enumerable.Range(1, DesktopPalette.Count).Select(n => DesktopPalette.ColorOf(n, onDark)).ToList();

            Assert.Equal(DesktopPalette.Count, colors.Distinct().Count());
            Assert.Equal(colors[0], DesktopPalette.ColorOf(DesktopPalette.Count + 1, onDark));
        }
    }

    [Fact]
    public void Colors_read_as_text_on_a_card_and_under_a_number()
    {
        for (int number = 1; number <= DesktopPalette.Count; number++)
        {
            Assert.True(DesktopPalette.ColorOf(number, onDark: true).ContrastWith(DarkCard) >= 4.5, $"desktop {number} on the dark card");
            Assert.True(DesktopPalette.ColorOf(number, onDark: true).ContrastWith(DarkInk) >= 4.5, $"dark ink on desktop {number}");
            Assert.True(DesktopPalette.ColorOf(number, onDark: false).ContrastWith(LightCard) >= 4.5, $"desktop {number} on the light card");
        }
    }

    [Fact]
    public void Contrast_goes_from_1_to_21()
    {
        Assert.Equal(1, LightCard.ContrastWith(LightCard), 3);
        Assert.Equal(21, LightCard.ContrastWith(new Rgb(0, 0, 0)), 3);
    }

    [Fact]
    public void A_desktop_number_starts_at_1() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DesktopPalette.ColorOf(0, onDark: true));
}

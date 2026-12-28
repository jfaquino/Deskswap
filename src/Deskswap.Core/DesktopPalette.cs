namespace Deskswap.Core;

/// <summary>An opaque color.</summary>
/// <param name="Red">The red part.</param>
/// <param name="Green">The green part.</param>
/// <param name="Blue">The blue part.</param>
public readonly record struct Rgb(byte Red, byte Green, byte Blue)
{
    /// <summary>Works out the contrast between two colors, as WCAG defines it.</summary>
    /// <param name="other">The other color.</param>
    /// <returns>The ratio, from 1 (the same) to 21 (black on white).</returns>
    public double ContrastWith(Rgb other)
    {
        double mine = Luminance();
        double theirs = other.Luminance();
        return (Math.Max(mine, theirs) + 0.05) / (Math.Min(mine, theirs) + 0.05);
    }

    private double Luminance()
    {
        return (0.2126 * Linear(Red)) + (0.7152 * Linear(Green)) + (0.0722 * Linear(Blue));

        static double Linear(byte part)
        {
            double value = part / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }
}

/// <summary>
/// The colors desktops are known by (docs/design-language.md): a desktop's color comes from its number, and repeats after
/// <see cref="Count"/> desktops. Color never stands alone: the number or name is always there too.
/// </summary>
public static class DesktopPalette
{
    // Coral, violet, teal, amber, blue, pink, lime, cyan. Neighbors differ in hue and in lightness.
    private static readonly Rgb[] Dark =
    [
        new(0xF0, 0x77, 0x5A), new(0x9A, 0x8C, 0xFF), new(0x35, 0xC9, 0xA0), new(0xF2, 0xB3, 0x3D),
        new(0x5A, 0xA9, 0xFF), new(0xF0, 0x7B, 0xB4), new(0xA6, 0xCF, 0x4A), new(0x4C, 0xC9, 0xE0),
    ];

    private static readonly Rgb[] Light =
    [
        new(0xBF, 0x42, 0x26), new(0x66, 0x55, 0xD9), new(0x0B, 0x7A, 0x5E), new(0x94, 0x5C, 0x00),
        new(0x1D, 0x69, 0xC4), new(0xB8, 0x36, 0x78), new(0x52, 0x74, 0x10), new(0x0A, 0x74, 0x87),
    ];

    /// <summary>Gets how many different colors there are.</summary>
    public static int Count => Dark.Length;

    /// <summary>Gets the color of a desktop.</summary>
    /// <param name="number">The desktop's 1-based number.</param>
    /// <param name="onDark">Whether it is drawn on the dark theme.</param>
    /// <returns>The color.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> is less than 1.</exception>
    public static Rgb ColorOf(int number, bool onDark)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        return (onDark ? Dark : Light)[(number - 1) % Count];
    }
}

using System.Numerics;

namespace Deskswap.Core;

/// <summary>
/// Where a picture of a window holds detail, cell by cell on an 8 by 8 grid: to tell a window that hasn't drawn since
/// it was shown again, which a capture catches as one flat color, or with only its title bar drawn (design §6.2). Its
/// picture from before it was hidden says which parts of it had anything in them; parts that were empty then, a video
/// that changed, or other windows over it, look alike either way.
/// </summary>
/// <param name="Cells">One bit per cell, <c>row * 8 + column</c>, set where the cell isn't one flat color.</param>
/// <param name="Width">The width of the area measured, in its picture's pixels.</param>
/// <param name="Height">The height of the area measured.</param>
public readonly record struct WindowDetail(ulong Cells, int Width, int Height)
{
    /// <summary>Cells per side.</summary>
    public const int Side = 8;

    /// <summary>Points looked at per cell, per side.</summary>
    private const int Samples = 4;

    /// <summary>How far a point's color may be from the cell's first point and still count as the same, per channel.</summary>
    private const int Tolerance = 8;

    /// <summary>Fewer cells than this gone flat is a window that changed a little (a hover, a caret), not one undrawn.</summary>
    private const int MinVanished = 4;

    /// <summary>Gets how many cells hold detail.</summary>
    public int Count => BitOperations.PopCount(Cells);

    /// <summary>Measures an area of a picture.</summary>
    /// <param name="pixels">The picture's pixels, 0xAARRGGBB, top row first.</param>
    /// <param name="stride">Pixels per row of <paramref name="pixels"/>.</param>
    /// <param name="area">The area, in the picture's pixels; it must lie inside the picture.</param>
    /// <returns>Its detail; no cell has any if it is too small to tell.</returns>
    public static WindowDetail Measure(ReadOnlySpan<uint> pixels, int stride, ScreenRect area) =>
        Measure(pixels, stride, area, area.Width, area.Height);

    /// <summary>
    /// Measures an area of a picture as if it were scaled to another size first, smoothly (each point the average of
    /// the pixels it stands for), the way a window's card picture is: to compare it with an earlier picture of that
    /// size. Measured at its own size, a screen picture's points fall far apart, on whatever is under them; thin
    /// text on a plain page falls between them, where the smaller picture's blur has it in every point, and a window
    /// that had drawn looked undrawn (#36).
    /// </summary>
    /// <param name="pixels">The picture's pixels, 0xAARRGGBB, top row first.</param>
    /// <param name="stride">Pixels per row of <paramref name="pixels"/>.</param>
    /// <param name="area">The area, in the picture's pixels; it must lie inside the picture.</param>
    /// <param name="scaledWidth">The width to measure it at, as the earlier picture's (<see cref="Width"/>).</param>
    /// <param name="scaledHeight">The height to measure it at.</param>
    /// <returns>Its detail, with the area's own size; no cell has any if it is too small to tell at that size.</returns>
    public static WindowDetail Measure(ReadOnlySpan<uint> pixels, int stride, ScreenRect area, int scaledWidth, int scaledHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(area.Left);
        ArgumentOutOfRangeException.ThrowIfNegative(area.Top);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(area.Right, stride);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)(area.Bottom - 1) * stride + area.Right, pixels.Length);
        if (area.Width < Side * Samples || area.Height < Side * Samples || scaledWidth < Side * Samples || scaledHeight < Side * Samples)
        {
            return new WindowDetail(0, Math.Max(0, area.Width), Math.Max(0, area.Height));
        }

        // Never finer than the picture itself: a point is at least one of its pixels.
        var scaled = new Scaled(area, Math.Min(scaledWidth, area.Width), Math.Min(scaledHeight, area.Height));
        ulong cells = 0;
        for (int row = 0; row < Side; row++)
        {
            int top = row * scaled.Height / Side;
            int height = ((row + 1) * scaled.Height / Side) - top;
            for (int column = 0; column < Side; column++)
            {
                int left = column * scaled.Width / Side;
                int width = ((column + 1) * scaled.Width / Side) - left;
                if (HasDetail(pixels, stride, scaled, left, top, width, height))
                {
                    cells |= 1UL << ((row * Side) + column);
                }
            }
        }

        return new WindowDetail(cells, area.Width, area.Height);
    }

    /// <summary>
    /// Gets a value indicating whether a window looks as if it hasn't drawn since it was shown: much of what had
    /// detail in its earlier picture is one flat color now.
    /// </summary>
    /// <param name="before">Its picture from before it was hidden.</param>
    /// <param name="now">Its picture now.</param>
    /// <returns><see langword="true"/> if it looks undrawn; <see langword="false"/> if not, or if the two pictures aren't of the same shape (it was resized, or moved partly off its monitor).</returns>
    public static bool LooksUndrawn(WindowDetail before, WindowDetail now)
    {
        if (before.Width <= 0 || before.Height <= 0 || now.Width <= 0 || now.Height <= 0)
        {
            return false;
        }

        double shape = before.Width / (double)before.Height;
        if (Math.Abs((now.Width / (double)now.Height) - shape) > shape / 10)
        {
            return false;
        }

        int vanished = BitOperations.PopCount(before.Cells & ~now.Cells);
        return vanished >= MinVanished && vanished * 10 >= before.Count * 4;
    }

    /// <summary>Whether a cell, in the scaled picture's pixels, isn't one flat color at its sample points.</summary>
    private static bool HasDetail(ReadOnlySpan<uint> pixels, int stride, Scaled scaled, int left, int top, int width, int height)
    {
        uint first = scaled.Point(pixels, stride, left, top);
        for (int i = 0; i < Samples; i++)
        {
            int y = top + (i * (height - 1) / (Samples - 1));
            for (int j = 0; j < Samples; j++)
            {
                uint pixel = scaled.Point(pixels, stride, left + (j * (width - 1) / (Samples - 1)), y);
                if (Math.Abs((int)((pixel >> 16) & 0xFF) - (int)((first >> 16) & 0xFF)) > Tolerance
                    || Math.Abs((int)((pixel >> 8) & 0xFF) - (int)((first >> 8) & 0xFF)) > Tolerance
                    || Math.Abs((int)(pixel & 0xFF) - (int)(first & 0xFF)) > Tolerance)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>An area of a picture seen at another size: each of its pixels the average of those it covers.</summary>
    /// <param name="Area">The area, in the picture's pixels.</param>
    /// <param name="Width">The width it is seen at, at most the area's.</param>
    /// <param name="Height">The height it is seen at, at most the area's.</param>
    private readonly record struct Scaled(ScreenRect Area, int Width, int Height)
    {
        /// <summary>Gets one pixel of the scaled area: the picture's own pixel at full size, else the average of its block.</summary>
        public uint Point(ReadOnlySpan<uint> pixels, int stride, int x, int y)
        {
            int left = Area.Left + (int)((long)x * Area.Width / Width);
            int right = Math.Max(left + 1, Area.Left + (int)((long)(x + 1) * Area.Width / Width));
            int top = Area.Top + (int)((long)y * Area.Height / Height);
            int bottom = Math.Max(top + 1, Area.Top + (int)((long)(y + 1) * Area.Height / Height));
            if (right - left == 1 && bottom - top == 1)
            {
                return pixels[(top * stride) + left];
            }

            int r = 0, g = 0, b = 0;
            for (int row = top; row < bottom; row++)
            {
                foreach (uint pixel in pixels.Slice((row * stride) + left, right - left))
                {
                    r += (int)((pixel >> 16) & 0xFF);
                    g += (int)((pixel >> 8) & 0xFF);
                    b += (int)(pixel & 0xFF);
                }
            }

            int count = (right - left) * (bottom - top);
            return 0xFF000000u | ((uint)(r / count) << 16) | ((uint)(g / count) << 8) | (uint)(b / count);
        }
    }
}

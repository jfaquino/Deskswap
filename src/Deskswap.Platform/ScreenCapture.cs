using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Deskswap.Platform;

/// <summary>An image in memory: 32-bit BGRA pixels, top row first, with no padding between rows.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">The pixels, <c>Width * Height * 4</c> bytes.</param>
public sealed record PixelImage(int Width, int Height, byte[] Pixels)
{
    /// <summary>Gets the number of bytes per row.</summary>
    public int Stride => Width * 4;

    /// <summary>Measures where the image holds detail, to compare a window's picture with a later one.</summary>
    /// <returns>Its detail.</returns>
    public WindowDetail Detail() =>
        WindowDetail.Measure(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Pixels), Width, new ScreenRect(0, 0, Width, Height));

    /// <summary>Measures where the image holds detail as if it were scaled to an earlier picture's size, to compare the two.</summary>
    /// <param name="like">The earlier picture's detail: its size is used.</param>
    /// <returns>Its detail.</returns>
    public WindowDetail Detail(WindowDetail like) =>
        WindowDetail.Measure(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Pixels), Width, new ScreenRect(0, 0, Width, Height), like.Width, like.Height);

    /// <summary>Copies a rectangle out of the image (clipped to the image).</summary>
    /// <param name="area">The rectangle, in this image's pixels.</param>
    /// <returns>The copy, or <see langword="null"/> if the rectangle is outside the image.</returns>
    public PixelImage? Crop(ScreenRect area)
    {
        int left = Math.Max(0, area.Left);
        int top = Math.Max(0, area.Top);
        int right = Math.Min(Width, area.Right);
        int bottom = Math.Min(Height, area.Bottom);
        if (right - left < 2 || bottom - top < 2)
        {
            return null;
        }

        int width = right - left;
        int height = bottom - top;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            Array.Copy(Pixels, ((top + y) * Stride) + (left * 4), pixels, y * width * 4, width * 4);
        }

        return new PixelImage(width, height, pixels);
    }

    /// <summary>Makes a smaller copy by averaging blocks of pixels (cheap and smooth for whole-number factors).</summary>
    /// <param name="maxWidth">The largest width of the result.</param>
    /// <returns>The smaller image, or this one if it is already small enough.</returns>
    public PixelImage Downscale(int maxWidth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        if (Width <= maxWidth)
        {
            return this;
        }

        int factor = (int)Math.Ceiling(Width / (double)maxWidth);
        int width = Width / factor;
        int height = Math.Max(1, Height / factor);
        var pixels = new byte[width * height * 4];
        int count = factor * factor;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int b = 0, g = 0, r = 0;
                for (int dy = 0; dy < factor; dy++)
                {
                    int row = (((y * factor) + dy) * Stride) + (x * factor * 4);
                    for (int dx = 0; dx < factor; dx++)
                    {
                        int i = row + (dx * 4);
                        b += Pixels[i];
                        g += Pixels[i + 1];
                        r += Pixels[i + 2];
                    }
                }

                int o = ((y * width) + x) * 4;
                pixels[o] = (byte)(b / count);
                pixels[o + 1] = (byte)(g / count);
                pixels[o + 2] = (byte)(r / count);
                pixels[o + 3] = 255;
            }
        }

        return new PixelImage(width, height, pixels);
    }
}

/// <summary>
/// Captures what a monitor shows, downscaled, for the overview's desktop previews and backdrop (overview-ux.md §9).
/// Images are kept in memory only, never written to disk. Deskswap's own windows stay visible to other capture
/// tools, so callers take snapshots only while those windows are hidden (after <see cref="WaitForCompositor"/>), or
/// hide them from capture for that moment (<see cref="WindowStyling.SetHiddenFromCapture"/>).
/// </summary>
public static class ScreenCapture
{
    private const int Halftone = 4;

    /// <summary><c>PW_RENDERFULLCONTENT</c>: lets <c>PrintWindow</c> read what the compositor has of the window.</summary>
    private const Windows.Win32.Storage.Xps.PRINT_WINDOW_FLAGS RenderFullContent = (Windows.Win32.Storage.Xps.PRINT_WINDOW_FLAGS)2;

    /// <summary>
    /// Waits until the compositor has drawn the next frame, so windows just hidden (or hidden from capture) are no
    /// longer in what a capture reads. Takes up to one refresh interval.
    /// </summary>
    public static void WaitForCompositor() => _ = PInvoke.DwmFlush();

    /// <summary>Captures part of the screen, scaled down so it is at most <paramref name="maxWidth"/> pixels wide.</summary>
    /// <param name="source">The screen rectangle, in physical pixels.</param>
    /// <param name="maxWidth">The largest width of the result.</param>
    /// <returns>The image, or <see langword="null"/> if the screen couldn't be read (e.g. the session is locked).</returns>
    public static unsafe PixelImage? Capture(ScreenRect source, int maxWidth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        if (source.Width <= 0 || source.Height <= 0)
        {
            return null;
        }

        var screen = PInvoke.GetDC(HWND.Null);
        if (screen.IsNull)
        {
            return null;
        }

        try
        {
            return Scale(screen, source, maxWidth);
        }
        finally
        {
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    /// <summary>
    /// Gets a window's own content, as if nothing covered it, scaled down so it is at most <paramref name="maxWidth"/>
    /// pixels wide: its visible frame, without the invisible resize borders. Unlike <see cref="Capture"/>, other
    /// windows over it aren't in the picture, and neither are Deskswap's own windows.
    /// </summary>
    /// <remarks>
    /// The window draws it on request (<c>PrintWindow</c>), which takes a few milliseconds; a window that isn't
    /// responding is skipped, so it can never block Deskswap. Some windows (games, protected video) draw nothing.
    /// </remarks>
    /// <param name="window">The window handle; it must be visible and not minimized.</param>
    /// <param name="maxWidth">The largest width of the result.</param>
    /// <returns>The image, or <see langword="null"/> if the window couldn't be drawn or drew nothing.</returns>
    public static PixelImage? CaptureWindow(nint window, int maxWidth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        if (WindowInspector.IsHung(window) || !WindowInspector.TryGetFrame(window, out var frame, out var outer)
            || outer.Width <= 0 || outer.Height <= 0 || frame.Intersect(outer) is not { } visible)
        {
            return null;
        }

        var screen = PInvoke.GetDC(HWND.Null);
        if (screen.IsNull)
        {
            return null;
        }

        var memory = PInvoke.CreateCompatibleDC(screen);
        var bitmap = PInvoke.CreateCompatibleBitmap(screen, outer.Width, outer.Height);
        try
        {
            if (memory.IsNull || bitmap.IsNull)
            {
                return null;
            }

            var previous = PInvoke.SelectObject(memory, bitmap);
            try
            {
                return PInvoke.PrintWindow(new HWND(window), memory, RenderFullContent)
                    && Scale(memory, visible.Offset(-outer.Left, -outer.Top), maxWidth) is { } image && !IsBlank(image)
                    ? image
                    : null;
            }
            finally
            {
                PInvoke.SelectObject(memory, previous);
            }
        }
        finally
        {
            if (!bitmap.IsNull)
            {
                PInvoke.DeleteObject(bitmap);
            }

            PInvoke.DeleteDC(memory);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    /// <summary>Gets a value indicating whether an image is all black, as windows that can't be drawn come out.</summary>
    private static bool IsBlank(PixelImage image)
    {
        var pixels = image.Pixels;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0 || pixels[i + 1] != 0 || pixels[i + 2] != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Copies part of a device context into an image, scaled down to at most <paramref name="maxWidth"/> wide.</summary>
    private static unsafe PixelImage? Scale(HDC from, ScreenRect source, int maxWidth)
    {
        int width = Math.Min(source.Width, maxWidth);
        int height = Math.Max(1, (int)Math.Round(source.Height * (double)width / source.Width));

        var memory = PInvoke.CreateCompatibleDC(from);
        try
        {
            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)sizeof(BITMAPINFOHEADER),
                    biWidth = width,
                    biHeight = -height, // Top-down rows.
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                },
            };

            void* bits;
            var bitmap = PInvoke.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            if (bitmap.IsNull || bits is null)
            {
                return null;
            }

            try
            {
                var previous = PInvoke.SelectObject(memory, bitmap);
                _ = PInvoke.SetStretchBltMode(memory, (STRETCH_BLT_MODE)Halftone);
                _ = PInvoke.SetBrushOrgEx(memory, 0, 0, null);
                bool copied = PInvoke.StretchBlt(
                    memory, 0, 0, width, height,
                    from, source.Left, source.Top, source.Width, source.Height,
                    ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT);
                PInvoke.SelectObject(memory, previous);
                if (!copied)
                {
                    return null;
                }

                var pixels = new byte[width * height * 4];
                new ReadOnlySpan<byte>(bits, pixels.Length).CopyTo(pixels);
                return new PixelImage(width, height, pixels);
            }
            finally
            {
                PInvoke.DeleteObject(bitmap);
            }
        }
        finally
        {
            PInvoke.DeleteDC(memory);
        }
    }
}

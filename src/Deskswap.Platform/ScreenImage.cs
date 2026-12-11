using System.Diagnostics;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>What taking full-size pictures of the screen cost, for the log (design §12).</summary>
/// <param name="AllocateMs">Time spent getting memory for them, in ms (new pages cost more than reused ones).</param>
/// <param name="CopyMs">Time spent copying from the screen, in ms.</param>
/// <param name="Captures">How many times the screen was read.</param>
/// <param name="BuffersReused">How many reads went into memory kept from an earlier slide.</param>
public readonly record struct CaptureCost(double AllocateMs, double CopyMs, int Captures, int BuffersReused)
{
    /// <summary>Adds up two costs.</summary>
    /// <param name="left">One cost.</param>
    /// <param name="right">The other.</param>
    /// <returns>The sum.</returns>
    public static CaptureCost operator +(CaptureCost left, CaptureCost right) => new(
        left.AllocateMs + right.AllocateMs,
        left.CopyMs + right.CopyMs,
        left.Captures + right.Captures,
        left.BuffersReused + right.BuffersReused);

    /// <summary>Adds up two costs.</summary>
    /// <param name="left">One cost.</param>
    /// <param name="right">The other.</param>
    /// <returns>The sum.</returns>
    public static CaptureCost Add(CaptureCost left, CaptureCost right) => left + right;
}

/// <summary>
/// A full-resolution picture of part of the screen, in native memory (a GDI DIB section), for the slide animation
/// (design §6.2). It is large (a 4K monitor is about 33 MB), so it lives only while a slide needs it: it is shared by
/// reference counting, and when the last holder disposes it its memory goes back to a small pool for the next slide
/// for a few seconds (<see cref="PixelBuffer"/>), then to Windows, without waiting for a garbage collection.
/// Thread-safe.
/// </summary>
/// <remarks>
/// Pictures are read from the screen with plain <c>BitBlt</c> (<c>SRCCOPY</c>): Windows reads what the compositor
/// shows, layered windows included and windows hidden from capture left out, and it reflects a change to Deskswap's
/// own windows (one just hidden, destroyed or hidden from capture) at once, without waiting for a frame (measured with
/// <c>tools/Deskswap.CaptureBench</c>). <c>CAPTUREBLT</c> adds nothing under the compositor and makes the mouse
/// pointer flicker. Each read of the screen waits about a frame for the compositor, whatever its size, so
/// <see cref="CaptureAll"/> reads neighbouring areas together.
/// </remarks>
public sealed unsafe class ScreenImage : IDisposable
{
    private const int Halftone = 4;
    private const int ColorOnColor = 3;

    private readonly PixelBuffer _buffer;
    private readonly int _x; // Where the picture is in the buffer.
    private readonly int _y;
    private int _references = 1;

    private ScreenImage(ScreenRect source, PixelBuffer buffer, int x, int y)
    {
        Source = source;
        _buffer = buffer;
        _x = x;
        _y = y;
    }

    /// <summary>Gets the screen rectangle the picture shows, in physical pixels (also its size: one pixel per pixel).</summary>
    public ScreenRect Source { get; }

    /// <summary>Captures part of the screen at full resolution.</summary>
    /// <param name="source">The screen rectangle, in physical pixels.</param>
    /// <returns>The picture, or <see langword="null"/> if the screen couldn't be read (e.g. the session is locked).</returns>
    public static ScreenImage? Capture(ScreenRect source) => Capture(source, out _);

    /// <summary>Captures part of the screen at full resolution, and says what that cost.</summary>
    /// <param name="source">The screen rectangle, in physical pixels.</param>
    /// <param name="cost">What it cost, for the log.</param>
    /// <returns>The picture, or <see langword="null"/> if the screen couldn't be read (e.g. the session is locked).</returns>
    public static ScreenImage? Capture(ScreenRect source, out CaptureCost cost) => CaptureAll([source], out cost)[0];

    /// <summary>
    /// Captures several parts of the screen at full resolution, all as they are at the same moment: neighbouring ones
    /// in one read of the screen (<see cref="CaptureGroups"/>), sharing its memory.
    /// </summary>
    /// <param name="sources">The screen rectangles, in physical pixels.</param>
    /// <param name="cost">What it cost, for the log.</param>
    /// <returns>A picture per rectangle, in the same order; <see langword="null"/> for one that couldn't be read.</returns>
    public static IReadOnlyList<ScreenImage?> CaptureAll(IReadOnlyList<ScreenRect> sources, out CaptureCost cost)
    {
        ArgumentNullException.ThrowIfNull(sources);
        cost = default;
        var pictures = new ScreenImage?[sources.Count];
        if (sources.Count == 0)
        {
            return pictures;
        }

        var screen = PInvoke.GetDC(HWND.Null);
        if (screen.IsNull)
        {
            return pictures;
        }

        var memory = PInvoke.CreateCompatibleDC(screen);
        try
        {
            if (memory.IsNull)
            {
                return pictures;
            }

            foreach (var group in CaptureGroups.Plan(sources))
            {
                var area = group.Capture;
                if (area.Width <= 0 || area.Height <= 0)
                {
                    continue;
                }

                long start = Stopwatch.GetTimestamp();
                var buffer = PixelBuffer.Rent(area.Width, area.Height, out bool reused);
                if (buffer is null)
                {
                    continue;
                }

                long rented = Stopwatch.GetTimestamp();
                var previous = PInvoke.SelectObject(memory, buffer.Bitmap);
                bool copied = PInvoke.BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, ROP_CODE.SRCCOPY);
                PInvoke.SelectObject(memory, previous);
                long done = Stopwatch.GetTimestamp();
                cost += new CaptureCost(
                    Stopwatch.GetElapsedTime(start, rented).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(rented, done).TotalMilliseconds,
                    Captures: 1,
                    BuffersReused: reused ? 1 : 0);
                if (copied)
                {
                    foreach (int member in group.Members)
                    {
                        var source = sources[member];
                        pictures[member] = new ScreenImage(source, buffer.Retain(), source.Left - area.Left, source.Top - area.Top);
                    }
                }

                buffer.Release(); // The pictures hold their own references.
            }

            return pictures;
        }
        finally
        {
            if (!memory.IsNull)
            {
                PInvoke.DeleteDC(memory);
            }

            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    /// <summary>
    /// Frees the memory kept for the next slide's pictures now, rather than a few seconds after the last slide (the
    /// displays changed, or Deskswap pauses or exits).
    /// </summary>
    public static void ReleaseKeptMemory() => PixelBuffer.ReleaseKept();

    /// <summary>Takes another reference: the picture stays alive until each holder has disposed it.</summary>
    /// <returns>This picture.</returns>
    /// <exception cref="ObjectDisposedException">Every reference was already released.</exception>
    public ScreenImage Retain()
    {
        int references;
        do
        {
            references = Volatile.Read(ref _references);
            ObjectDisposedException.ThrowIf(references <= 0, this);
        }
        while (Interlocked.CompareExchange(ref _references, references + 1, references) != references);

        return this;
    }

    /// <summary>Releases this holder's reference; the memory goes with the last one.</summary>
    public void Dispose()
    {
        if (Interlocked.Decrement(ref _references) == 0)
        {
            _buffer.Release();
        }
    }

    /// <summary>
    /// Gets whether part of the picture is all one color, as a window that hasn't drawn anything yet looks (a WebView2
    /// app shown after being hidden a while can show its plain background for a moment, design §6.2). Samples a grid of
    /// points a few pixels in from the edges.
    /// </summary>
    /// <param name="part">The part, in screen pixels; only what is inside the picture counts.</param>
    /// <param name="color">The color, as 0xRRGGBB, if it is plain.</param>
    /// <returns><see langword="true"/> if nearly every point has the same color; <see langword="false"/> if not, or if too little of it is in the picture to tell.</returns>
    public bool IsPlain(ScreenRect part, out uint color)
    {
        const int Inset = 4;
        const int Points = 24; // Per side.
        const int MinSize = 64;
        const int Tolerance = 6; // Per channel.
        color = 0;
        if (part.Intersect(Source) is not { } inside || inside.Width < MinSize || inside.Height < MinSize)
        {
            return false;
        }

        int left = inside.Left - Source.Left + _x + Inset;
        int top = inside.Top - Source.Top + _y + Inset;
        int width = inside.Width - (2 * Inset);
        int height = inside.Height - (2 * Inset);
        uint first = _buffer.Bits[(top * _buffer.Width) + left] & 0xFFFFFF;
        int differing = 0;
        for (int row = 0; row < Points; row++)
        {
            int y = top + (row * (height - 1) / (Points - 1));
            for (int column = 0; column < Points; column++)
            {
                uint pixel = _buffer.Bits[(y * _buffer.Width) + left + (column * (width - 1) / (Points - 1))] & 0xFFFFFF;
                if (Math.Abs((int)(pixel >> 16) - (int)(first >> 16)) > Tolerance
                    || Math.Abs((int)((pixel >> 8) & 0xFF) - (int)((first >> 8) & 0xFF)) > Tolerance
                    || Math.Abs((int)(pixel & 0xFF) - (int)(first & 0xFF)) > Tolerance)
                {
                    differing++;
                }
            }
        }

        color = first;
        return differing <= Points * Points / 100; // A stray point or so: a cursor, a caret.
    }

    /// <summary>Measures where a part of the picture holds detail, as a window's picture is compared with an earlier one.</summary>
    /// <param name="part">The part, in screen pixels; only what is inside the picture counts.</param>
    /// <returns>Its detail; or <see langword="null"/> if none of it is in the picture.</returns>
    public WindowDetail? DetailOf(ScreenRect part) => DetailOf(part, int.MaxValue, int.MaxValue);

    /// <summary>
    /// Measures where a part of the picture holds detail as if it were scaled to an earlier picture's size, to compare
    /// the two (<see cref="WindowDetail.Measure(ReadOnlySpan{uint}, int, ScreenRect, int, int)"/>).
    /// </summary>
    /// <param name="part">The part, in screen pixels; only what is inside the picture counts.</param>
    /// <param name="scaledWidth">The earlier picture's width.</param>
    /// <param name="scaledHeight">The earlier picture's height.</param>
    /// <returns>Its detail; or <see langword="null"/> if none of it is in the picture.</returns>
    public WindowDetail? DetailOf(ScreenRect part, int scaledWidth, int scaledHeight)
    {
        if (part.Intersect(Source) is not { } inside)
        {
            return null;
        }

        var pixels = new ReadOnlySpan<uint>(_buffer.Bits, _buffer.Width * _buffer.Height);
        return WindowDetail.Measure(pixels, _buffer.Width, inside.Offset(_x - Source.Left, _y - Source.Top), scaledWidth, scaledHeight);
    }

    /// <summary>
    /// Makes a smaller copy, smoothly scaled (for the overview's desktop cards, which cut windows out of it).
    /// </summary>
    /// <param name="maxWidth">The largest width of the result.</param>
    /// <returns>The copy, or <see langword="null"/> if it couldn't be made.</returns>
    public PixelImage? Downscale(int maxWidth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        int width = Math.Min(Source.Width, maxWidth);
        int height = Math.Max(1, (int)Math.Round(Source.Height * (double)width / Source.Width));
        var memory = PInvoke.CreateCompatibleDC(HDC.Null);
        if (memory.IsNull)
        {
            return null;
        }

        try
        {
            var target = PixelBuffer.Header(width, height);
            void* bits;
            var bitmap = PInvoke.CreateDIBSection(memory, &target, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            if (bitmap.IsNull || bits is null)
            {
                return null;
            }

            try
            {
                var previous = PInvoke.SelectObject(memory, bitmap);
                _ = PInvoke.SetStretchBltMode(memory, (STRETCH_BLT_MODE)Halftone);
                _ = PInvoke.SetBrushOrgEx(memory, 0, 0, null);
                bool copied = Draw(memory, 0, 0, width, height, 0, 0, Source.Width, Source.Height);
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

    /// <summary>Makes a picture of part of a buffer's pixels (for tests). It takes its own reference to the buffer.</summary>
    /// <param name="source">The screen rectangle it stands for (also its size).</param>
    /// <param name="buffer">The buffer.</param>
    /// <param name="x">Where the picture's left edge is in the buffer.</param>
    /// <param name="y">Where the picture's top edge is in the buffer.</param>
    /// <returns>The picture.</returns>
    internal static ScreenImage FromBuffer(ScreenRect source, PixelBuffer buffer, int x, int y) => new(source, buffer.Retain(), x, y);

    /// <summary>
    /// Hands the whole picture to a layered window as its content, in one call (<c>UpdateLayeredWindow</c>, which copies
    /// it), with one opacity for all of it. The caller holds a reference.
    /// </summary>
    /// <param name="window">The layered window, of the picture's size.</param>
    /// <param name="alpha">0 (invisible) to 255 (opaque).</param>
    /// <returns><see langword="true"/> if Windows took it.</returns>
    internal bool PutOn(HWND window, byte alpha)
    {
        var memory = PInvoke.CreateCompatibleDC(HDC.Null);
        if (memory.IsNull)
        {
            return false;
        }

        try
        {
            // A bitmap can be selected into one device context at a time; two pictures cut from one read share it.
            lock (_buffer.SelectGate)
            {
                var previous = PInvoke.SelectObject(memory, _buffer.Bitmap);
                if (previous.IsNull)
                {
                    return false;
                }

                try
                {
                    var size = new SIZE(Source.Width, Source.Height);
                    var origin = new System.Drawing.Point(_x, _y);
                    var blend = ScreenCover.Blend(alpha);
                    return PInvoke.UpdateLayeredWindow(window, HDC.Null, null, &size, memory, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
                }
                finally
                {
                    PInvoke.SelectObject(memory, previous);
                }
            }
        }
        finally
        {
            PInvoke.DeleteDC(memory);
        }
    }

    /// <summary>Draws part of the picture one pixel per pixel (for tests). The caller holds a reference.</summary>
    /// <param name="target">The device context to draw into.</param>
    /// <param name="x">The left edge in <paramref name="target"/>.</param>
    /// <param name="y">The top edge in <paramref name="target"/>.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="sourceX">The left edge in the picture.</param>
    /// <param name="sourceY">The top edge in the picture.</param>
    /// <returns><see langword="true"/> if it was drawn.</returns>
    internal bool DrawAt(HDC target, int x, int y, int width, int height, int sourceX, int sourceY)
    {
        _ = PInvoke.SetStretchBltMode(target, (STRETCH_BLT_MODE)ColorOnColor);
        return Draw(target, x, y, width, height, sourceX, sourceY, width, height);
    }

    /// <summary>
    /// Draws from the pixels directly, so the bitmap is never selected into a device context (one at a time). The
    /// coordinates are the picture's own; it may be part of a larger buffer (a read of two monitors at once).
    /// </summary>
    private bool Draw(HDC target, int x, int y, int width, int height, int sourceX, int sourceY, int sourceWidth, int sourceHeight)
    {
        var info = PixelBuffer.Header(_buffer.Width, _buffer.Height);

        // StretchDIBits counts a top-down DIB's source rows from the bottom, as for a bottom-up one.
        int fromBottom = _buffer.Height - (_y + sourceY) - sourceHeight;
        return PInvoke.StretchDIBits(
            target, x, y, width, height,
            _x + sourceX, fromBottom, sourceWidth, sourceHeight,
            _buffer.Bits, &info, DIB_USAGE.DIB_RGB_COLORS, ROP_CODE.SRCCOPY) != 0;
    }
}

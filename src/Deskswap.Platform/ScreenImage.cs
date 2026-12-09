using System.Diagnostics;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Deskswap.Platform;

/// <summary>What taking full-size pictures of the screen cost, for the log (design §12).</summary>
/// <param name="AllocateMs">Time spent getting memory for them, in ms (new pages cost more than reused ones).</param>
/// <param name="CopyMs">Time spent copying from the screen, in ms.</param>
/// <param name="Captures">How many times the screen was read.</param>
/// <param name="BuffersReused">How many pictures went into memory kept from an earlier one.</param>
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
/// reference counting, and its memory is freed the moment the last holder disposes it, without waiting for a garbage
/// collection. Thread-safe.
/// </summary>
public sealed unsafe class ScreenImage : IDisposable
{
    private const int Halftone = 4;
    private const int ColorOnColor = 3;

    private readonly HBITMAP _bitmap;
    private readonly void* _bits;
    private int _references = 1;

    private ScreenImage(ScreenRect source, HBITMAP bitmap, void* bits)
    {
        Source = source;
        _bitmap = bitmap;
        _bits = bits;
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
    public static ScreenImage? Capture(ScreenRect source, out CaptureCost cost)
    {
        cost = default;
        if (source.Width <= 0 || source.Height <= 0)
        {
            return null;
        }

        var screen = PInvoke.GetDC(HWND.Null);
        if (screen.IsNull)
        {
            return null;
        }

        var memory = PInvoke.CreateCompatibleDC(screen);
        try
        {
            long start = Stopwatch.GetTimestamp();
            var info = Header(source.Width, source.Height);
            void* bits;
            var bitmap = PInvoke.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            if (bitmap.IsNull || bits is null)
            {
                return null;
            }

            long allocated = Stopwatch.GetTimestamp();
            var previous = PInvoke.SelectObject(memory, bitmap);
            bool copied = PInvoke.BitBlt(
                memory, 0, 0, source.Width, source.Height,
                screen, source.Left, source.Top,
                ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT);
            PInvoke.SelectObject(memory, previous);
            cost = new CaptureCost(
                Stopwatch.GetElapsedTime(start, allocated).TotalMilliseconds,
                Stopwatch.GetElapsedTime(allocated).TotalMilliseconds,
                Captures: 1,
                BuffersReused: 0);
            if (!copied)
            {
                PInvoke.DeleteObject(bitmap);
                return null;
            }

            return new ScreenImage(source, bitmap, bits);
        }
        finally
        {
            PInvoke.DeleteDC(memory);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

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

    /// <summary>Releases this holder's reference; the memory is freed with the last one.</summary>
    public void Dispose()
    {
        if (Interlocked.Decrement(ref _references) == 0)
        {
            PInvoke.DeleteObject(_bitmap);
        }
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
            var target = Header(width, height);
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

    /// <summary>Draws part of the picture one pixel per pixel. The caller holds a reference.</summary>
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

    /// <summary>Draws from the pixels directly, so the bitmap is never selected into a device context (one at a time).</summary>
    private bool Draw(HDC target, int x, int y, int width, int height, int sourceX, int sourceY, int sourceWidth, int sourceHeight)
    {
        var info = Header(Source.Width, Source.Height);
        return PInvoke.StretchDIBits(
            target, x, y, width, height,
            sourceX, sourceY, sourceWidth, sourceHeight,
            _bits, &info, DIB_USAGE.DIB_RGB_COLORS, ROP_CODE.SRCCOPY) != 0;
    }

    private static BITMAPINFO Header(int width, int height) => new()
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
}

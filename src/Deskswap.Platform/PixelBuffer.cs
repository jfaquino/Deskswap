using System.Diagnostics;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Deskswap.Platform;

/// <summary>
/// The memory behind full-size screen pictures (<see cref="ScreenImage"/>): a 32-bit top-down GDI DIB section, shared
/// by the pictures cut from it (both monitors of a swap come from one read of the screen) and counted by reference.
/// When the last picture lets go, the buffer is kept a few seconds for the next slide (a fresh one costs a page fault
/// per 4 KB as the screen is copied in: about 2 ms for a 1080p monitor, 9 ms for 4K), then freed (design §12).
/// Thread-safe.
/// </summary>
internal sealed unsafe class PixelBuffer
{
    /// <summary>How long a buffer is kept unused: switches mostly come in bursts, seconds apart.</summary>
    internal static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(10);

    // At most three buffers kept: one slide uses two per monitor (the old desktop's picture and the new one's), or one
    // for both monitors of a swap.
    private static readonly Lock s_gate = new();
    private static readonly ReusePool<(int Width, int Height), PixelBuffer> s_kept = new(maxItems: 3, maxPerKey: 2, KeptFor);
    private static readonly long s_epoch = Stopwatch.GetTimestamp();
    private static Timer? s_trimTimer;

    private readonly HBITMAP _bitmap;
    private int _references;

    private PixelBuffer(int width, int height, HBITMAP bitmap, uint* bits)
    {
        Width = width;
        Height = height;
        _bitmap = bitmap;
        Bits = bits;
    }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the pixels: BGRA, top row first, no padding between rows.</summary>
    public uint* Bits { get; }

    /// <summary>Gets the GDI bitmap, to select into a device context (one at a time).</summary>
    public HBITMAP Bitmap => _bitmap;

    /// <summary>Gets the lock to hold while <see cref="Bitmap"/> is selected into a device context.</summary>
    public Lock SelectGate { get; } = new();

    /// <summary>Gets how many buffers are kept for reuse right now (for tests and the log).</summary>
    internal static int KeptCount
    {
        get
        {
            lock (s_gate)
            {
                return s_kept.Count;
            }
        }
    }

    /// <summary>Gets a buffer of a size, reusing a kept one when there is one. The caller holds its one reference.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="reused">Whether it was a kept one.</param>
    /// <returns>The buffer, or <see langword="null"/> if Windows had no memory for it.</returns>
    public static PixelBuffer? Rent(int width, int height, out bool reused)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        PixelBuffer? buffer;
        lock (s_gate)
        {
            reused = s_kept.TryTake((width, height), out buffer);
        }

        buffer ??= Create(width, height);
        if (buffer is not null)
        {
            Volatile.Write(ref buffer._references, 1);
        }

        return buffer;
    }

    /// <summary>Frees every buffer kept for reuse now (the displays changed, or Deskswap is pausing or exiting).</summary>
    public static void ReleaseKept()
    {
        IReadOnlyList<PixelBuffer> dropped;
        lock (s_gate)
        {
            dropped = s_kept.Clear();
            s_trimTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        Free(dropped);
    }

    /// <summary>Takes another reference.</summary>
    /// <returns>This buffer.</returns>
    public PixelBuffer Retain()
    {
        int references = Interlocked.Increment(ref _references);
        Debug.Assert(references > 1, "A buffer was used after it was released.");
        return this;
    }

    /// <summary>Releases a reference; with the last one the buffer is kept for reuse a little while, then freed.</summary>
    public void Release()
    {
        if (Interlocked.Decrement(ref _references) != 0)
        {
            return;
        }

        IReadOnlyList<PixelBuffer> dropped;
        lock (s_gate)
        {
            dropped = s_kept.Return((Width, Height), this, Now);
            ScheduleTrim();
        }

        Free(dropped);
    }

    /// <summary>The 32-bit top-down DIB header for a size.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>The header.</returns>
    internal static BITMAPINFO Header(int width, int height) => new()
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

    private static TimeSpan Now => Stopwatch.GetElapsedTime(s_epoch);

    private static PixelBuffer? Create(int width, int height)
    {
        var info = Header(width, height);
        void* bits;
        var bitmap = PInvoke.CreateDIBSection(HDC.Null, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        return bitmap.IsNull || bits is null ? null : new PixelBuffer(width, height, bitmap, (uint*)bits);
    }

    private static void Free(IReadOnlyList<PixelBuffer> buffers)
    {
        foreach (var buffer in buffers)
        {
            PInvoke.DeleteObject(buffer._bitmap);
        }
    }

    /// <summary>Sets the timer for when the oldest kept buffer is due. Call under <see cref="s_gate"/>.</summary>
    private static void ScheduleTrim()
    {
        if (s_kept.NextExpiry is not { } due)
        {
            s_trimTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        s_trimTimer ??= new Timer(_ => Trim());
        var wait = due - Now;
        s_trimTimer.Change(wait < TimeSpan.Zero ? TimeSpan.Zero : wait + TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
    }

    private static void Trim()
    {
        IReadOnlyList<PixelBuffer> dropped;
        lock (s_gate)
        {
            dropped = s_kept.Trim(Now);
            ScheduleTrim();
        }

        Free(dropped);
    }
}

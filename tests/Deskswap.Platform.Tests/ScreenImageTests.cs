using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Deskswap.Platform.Tests;

/// <summary>
/// The slide's full-size pictures (design §6.2): several share one buffer (both monitors of a swap come from one read
/// of the screen), and buffers are kept a few seconds for the next slide. In memory only: nothing reads the screen.
/// </summary>
/// <remarks>The buffer pool is process-wide, so these tests run one after the other (one class).</remarks>
public unsafe class ScreenImageTests
{
    [Fact]
    public void A_picture_cut_from_a_shared_buffer_draws_its_own_part_the_right_way_up()
    {
        PixelBuffer.ReleaseKept();
        var buffer = Filled(6, 5);
        foreach (int top in new[] { 0, 1, 3 })
        {
            using var picture = ScreenImage.FromBuffer(new ScreenRect(100, 50, 103, 52), buffer, x: 2, y: top);

            var drawn = DrawWhole(picture);

            for (int y = 0; y < 2; y++)
            {
                for (int x = 0; x < 3; x++)
                {
                    Assert.Equal(Color(2 + x, top + y), drawn[(y * 3) + x]);
                }
            }
        }

        buffer.Release();
    }

    [Fact]
    public void Downscale_reads_only_the_pictures_own_part()
    {
        PixelBuffer.ReleaseKept();
        var buffer = Filled(6, 4);
        using var picture = ScreenImage.FromBuffer(new ScreenRect(0, 0, 3, 2), buffer, x: 3, y: 2);
        buffer.Release();

        var copy = picture.Downscale(maxWidth: 3)!; // Same size: a straight copy.

        Assert.Equal(3, copy.Width);
        Assert.Equal(2, copy.Height);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                int i = ((y * 3) + x) * 4;
                uint rgb = copy.Pixels[i] | ((uint)copy.Pixels[i + 1] << 8) | ((uint)copy.Pixels[i + 2] << 16);
                Assert.Equal(Color(3 + x, 2 + y), rgb);
            }
        }
    }

    [Fact]
    public void A_buffer_is_kept_for_the_next_picture_of_its_size_once_every_picture_lets_go()
    {
        PixelBuffer.ReleaseKept();
        var buffer = PixelBuffer.Rent(8, 2, out bool reused)!;
        Assert.False(reused);
        var left = ScreenImage.FromBuffer(new ScreenRect(0, 0, 4, 2), buffer, 0, 0);
        var right = ScreenImage.FromBuffer(new ScreenRect(4, 0, 8, 2), buffer, 4, 0);
        buffer.Release();

        left.Dispose();
        Assert.Equal(0, PixelBuffer.KeptCount); // The other picture still uses it.
        right.Retain().Dispose();
        right.Dispose();
        Assert.Equal(1, PixelBuffer.KeptCount);

        Assert.Null(PixelBuffer.Rent(4, 2, out _) is { } other ? Release(other) : null);
        var again = PixelBuffer.Rent(8, 2, out reused)!;
        Assert.True(reused);
        Assert.Same(buffer, again);
        again.Release();

        PixelBuffer.ReleaseKept();
        Assert.Equal(0, PixelBuffer.KeptCount);
    }

    [Fact]
    public void A_disposed_picture_cant_be_retained()
    {
        PixelBuffer.ReleaseKept();
        var buffer = PixelBuffer.Rent(2, 2, out _)!;
        var picture = ScreenImage.FromBuffer(new ScreenRect(0, 0, 2, 2), buffer, 0, 0);
        buffer.Release();
        picture.Dispose();

        Assert.Throws<ObjectDisposedException>(() => picture.Retain());
        PixelBuffer.ReleaseKept();
    }

    /// <summary>Releases a buffer the test didn't want, and says nothing came of it.</summary>
    private static object? Release(PixelBuffer buffer)
    {
        buffer.Release();
        return null;
    }

    /// <summary>A distinct color per pixel position.</summary>
    private static uint Color(int x, int y) => (uint)(0x102030 + (x * 0x000011) + (y * 0x110000));

    private static PixelBuffer Filled(int width, int height)
    {
        var buffer = PixelBuffer.Rent(width, height, out _)!;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                buffer.Bits[(y * width) + x] = 0xFF000000 | Color(x, y);
            }
        }

        return buffer;
    }

    /// <summary>Draws a whole picture into a new bitmap of its size and reads the pixels back (RGB).</summary>
    private static uint[] DrawWhole(ScreenImage picture)
    {
        int width = picture.Source.Width;
        int height = picture.Source.Height;
        var memory = PInvoke.CreateCompatibleDC(HDC.Null);
        var info = PixelBuffer.Header(width, height);
        void* bits;
        var bitmap = PInvoke.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        var previous = PInvoke.SelectObject(memory, bitmap);
        try
        {
            Assert.True(picture.DrawAt(memory, 0, 0, width, height, 0, 0));
            _ = PInvoke.GdiFlush();
            return [.. new ReadOnlySpan<uint>(bits, width * height).ToArray().Select(p => p & 0xFFFFFF)];
        }
        finally
        {
            PInvoke.SelectObject(memory, previous);
            PInvoke.DeleteObject(bitmap);
            PInvoke.DeleteDC(memory);
        }
    }
}

using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Deskswap.CaptureBench;

/// <summary>Reference screen captures in plain GDI, to compare the ways a full-size picture can be taken.</summary>
internal static unsafe class Gdi
{
    /// <summary>A capture into a new DIB section every time, freed right after (Deskswap's capture until this change).</summary>
    public static bool CaptureNew(ScreenRect area, bool captureBlt)
    {
        var screen = PInvoke.GetDC(HWND.Null);
        var memory = PInvoke.CreateCompatibleDC(screen);
        try
        {
            var info = Header(area.Width, area.Height);
            void* bits;
            var bitmap = PInvoke.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            if (bitmap.IsNull)
            {
                return false;
            }

            var previous = PInvoke.SelectObject(memory, bitmap);
            bool copied = Blt(memory, screen, area, captureBlt);
            PInvoke.SelectObject(memory, previous);
            PInvoke.DeleteObject(bitmap);
            return copied;
        }
        finally
        {
            PInvoke.DeleteDC(memory);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    /// <summary>Reads the color at a point of a capture of an area, with or without <c>CAPTUREBLT</c>.</summary>
    public static uint PixelAt(ScreenRect area, int x, int y, bool captureBlt)
    {
        using var buffer = new Buffer(area.Width, area.Height);
        return buffer.Capture(area, captureBlt) ? buffer.Pixel(x - area.Left, y - area.Top) : 0xDEADBEEF;
    }

    private static bool Blt(HDC memory, HDC screen, ScreenRect area, bool captureBlt) =>
        PInvoke.BitBlt(
            memory, 0, 0, area.Width, area.Height,
            screen, area.Left, area.Top,
            captureBlt ? ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT : ROP_CODE.SRCCOPY);

    internal static BITMAPINFO Header(int width, int height) => new()
    {
        bmiHeader = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0,
        },
    };

    /// <summary>A device-dependent bitmap, made compatible with the screen, captured into again and again.</summary>
    internal sealed class Compatible : IDisposable
    {
        private readonly HDC _memory;
        private readonly HBITMAP _bitmap;
        private readonly HGDIOBJ _previous;

        public Compatible(int width, int height)
        {
            var screen = PInvoke.GetDC(HWND.Null);
            _memory = PInvoke.CreateCompatibleDC(screen);
            _bitmap = PInvoke.CreateCompatibleBitmap(screen, width, height);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
            _previous = PInvoke.SelectObject(_memory, _bitmap);
        }

        public HDC Memory => _memory;

        public bool Capture(ScreenRect area)
        {
            var screen = PInvoke.GetDC(HWND.Null);
            try
            {
                return Blt(_memory, screen, area, captureBlt: false);
            }
            finally
            {
                _ = PInvoke.ReleaseDC(HWND.Null, screen);
            }
        }

        public void Dispose()
        {
            PInvoke.SelectObject(_memory, _previous);
            PInvoke.DeleteObject(_bitmap);
            PInvoke.DeleteDC(_memory);
        }
    }

    /// <summary>One DIB section kept selected into a memory DC and captured into again and again.</summary>
    internal sealed class Buffer : IDisposable
    {
        private readonly HDC _memory;
        private readonly HBITMAP _bitmap;
        private readonly HGDIOBJ _previous;
        private readonly uint* _bits;
        private readonly int _width;

        public Buffer(int width, int height)
        {
            _width = width;
            _memory = PInvoke.CreateCompatibleDC(HDC.Null);
            var info = Header(width, height);
            void* bits;
            _bitmap = PInvoke.CreateDIBSection(_memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            _bits = (uint*)bits;
            _previous = PInvoke.SelectObject(_memory, _bitmap);
        }

        public uint* Bits => _bits;

        public HDC Memory => _memory;

        public bool Capture(ScreenRect area, bool captureBlt)
        {
            var screen = PInvoke.GetDC(HWND.Null);
            try
            {
                return Blt(_memory, screen, area, captureBlt);
            }
            finally
            {
                _ = PInvoke.ReleaseDC(HWND.Null, screen);
            }
        }

        public uint Pixel(int x, int y)
        {
            _ = PInvoke.GdiFlush();
            return _bits[(y * _width) + x] & 0xFFFFFF;
        }

        public void Dispose()
        {
            PInvoke.SelectObject(_memory, _previous);
            PInvoke.DeleteObject(_bitmap);
            PInvoke.DeleteDC(_memory);
        }
    }
}

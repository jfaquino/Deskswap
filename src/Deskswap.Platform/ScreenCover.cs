using System.Runtime.InteropServices;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>
/// A still picture of part of the screen, shown exactly over it, that can slide aside or fade to reveal what is
/// really there (the slide animation, design §6.2). It is one of Deskswap's own windows: topmost, click-through, never
/// activated, not in the taskbar or <c>Alt+Tab</c>. Its content is painted once, synchronously, before it becomes
/// visible, so it covers the screen from its first frame; moving it costs no drawing (the compositor moves it).
/// Whatever slides past the edge of the covered area is cut off, so it never shows on a neighbouring monitor.
/// </summary>
/// <remarks>
/// Create, change and dispose a cover on one thread, which must call <see cref="PumpMessages"/> while it has covers
/// (Windows sends their window messages to it).
/// </remarks>
public sealed class ScreenCover : IDisposable
{
    private const string ClassName = "Deskswap.ScreenCover";

    private static readonly Lock s_gate = new();
    private static readonly Dictionary<nint, ScreenCover> s_covers = [];
    private static WNDPROC? s_windowProcedure; // Rooted for the life of the process: the class keeps pointing at it.
    private static bool s_registered;

    private readonly HWND _hwnd;
    private readonly ScreenImage _image;
    private readonly ScreenRect _area;
    private int _offset;
    private bool _disposed;

    private ScreenCover(HWND hwnd, ScreenImage image, ScreenRect area)
    {
        _hwnd = hwnd;
        _image = image;
        _area = area;
    }

    /// <summary>Gets the screen area the cover is over, in physical pixels.</summary>
    public ScreenRect Area => _area;

    /// <summary>Covers the screen area a picture was taken of with that picture, above every normal window.</summary>
    /// <param name="image">The picture; the cover takes its own reference and releases it when disposed.</param>
    /// <returns>The cover, on screen; or <see langword="null"/> if Windows refused to create its window.</returns>
    public static unsafe ScreenCover? Show(ScreenImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        EnsureClass();
        var area = image.Source;
        var picture = image.Retain(); // Before the window exists: a picture already released never gets one.
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE
                | WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED,
            ClassName,
            "Deskswap slide",
            WINDOW_STYLE.WS_POPUP,
            area.Left,
            area.Top,
            area.Width,
            area.Height,
            HWND.Null,
            null,
            null,
            null);
        if (hwnd.IsNull)
        {
            picture.Dispose();
            return null;
        }

        var cover = new ScreenCover(hwnd, picture, area);
        lock (s_gate)
        {
            s_covers[hwnd] = cover;
        }

        // Invisible until painted, so its first visible frame is the picture (never an empty window).
        _ = PInvoke.SetLayeredWindowAttributes(hwnd, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        _ = PInvoke.SetWindowPos(
            hwnd,
            HWND.HWND_TOPMOST,
            area.Left,
            area.Top,
            area.Width,
            area.Height,
            SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        _ = PInvoke.UpdateWindow(hwnd);
        _ = PInvoke.GdiFlush();
        _ = PInvoke.SetLayeredWindowAttributes(hwnd, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        return cover;
    }

    /// <summary>Handles the window messages Windows sent to this thread's covers. Call often while covers exist.</summary>
    public static void PumpMessages()
    {
        while (PInvoke.PeekMessage(out var message, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
        {
            _ = PInvoke.TranslateMessage(message);
            _ = PInvoke.DispatchMessage(message);
        }
    }

    /// <summary>
    /// Moves the picture sideways; the part that leaves the covered area is cut off, and what it uncovers shows the
    /// screen as it really is.
    /// </summary>
    /// <param name="offset">How far, in pixels: negative moves it left, positive right. Zero puts it back in place.</param>
    public void Slide(int offset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        offset = Math.Clamp(offset, -_area.Width, _area.Width);
        if (offset == _offset)
        {
            return;
        }

        _offset = offset;

        // The visible part, in the window's own coordinates once moved: what is still over the covered area.
        int left = Math.Max(0, -offset);
        int right = Math.Min(_area.Width, _area.Width - offset);
        var region = PInvoke.CreateRectRgn(left, 0, right, _area.Height);
        if (!region.IsNull && PInvoke.SetWindowRgn(_hwnd, region, false) == 0)
        {
            PInvoke.DeleteObject(region); // Windows owns the region only if it was accepted.
        }

        _ = PInvoke.SetWindowPos(
            _hwnd,
            HWND.Null,
            _area.Left + offset,
            _area.Top,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }

    /// <summary>Sets how opaque the picture is.</summary>
    /// <param name="alpha">0 (invisible) to 255 (opaque).</param>
    public void SetOpacity(byte alpha)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = PInvoke.SetLayeredWindowAttributes(_hwnd, default, alpha, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
    }

    /// <summary>Removes the cover from the screen at once and releases its picture.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = PInvoke.DestroyWindow(_hwnd);
        lock (s_gate)
        {
            s_covers.Remove(_hwnd);
        }

        _image.Dispose();
    }

    private static unsafe void EnsureClass()
    {
        lock (s_gate)
        {
            if (s_registered)
            {
                return;
            }

            s_windowProcedure = WindowProcedure;
            fixed (char* name = ClassName)
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    lpfnWndProc = s_windowProcedure,
                    hInstance = (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value,
                    lpszClassName = name,
                };
                if (PInvoke.RegisterClassEx(windowClass) == 0)
                {
                    throw new InvalidOperationException($"Could not register the slide window class (error {Marshal.GetLastPInvokeError()}).");
                }
            }

            s_registered = true;
        }
    }

    private static LRESULT WindowProcedure(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case PInvoke.WM_PAINT:
                Paint(hwnd);
                return default;
            case PInvoke.WM_NCHITTEST:
                return new LRESULT(PInvoke.HTTRANSPARENT); // Never in the way of the mouse.
            case PInvoke.WM_MOUSEACTIVATE:
                return new LRESULT((nint)PInvoke.MA_NOACTIVATE); // Never takes focus.
            default:
                return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
        }
    }

    private static void Paint(HWND hwnd)
    {
        var hdc = PInvoke.BeginPaint(hwnd, out var paint);
        try
        {
            ScreenCover? cover;
            lock (s_gate)
            {
                s_covers.TryGetValue(hwnd, out cover);
            }

            if (cover is not null && !hdc.IsNull)
            {
                _ = cover._image.DrawAt(hdc, 0, 0, cover._area.Width, cover._area.Height, 0, 0);
            }
        }
        finally
        {
            _ = PInvoke.EndPaint(hwnd, paint);
        }
    }
}

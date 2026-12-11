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
/// activated, not in the taskbar or <c>Alt+Tab</c>. Its picture is handed to the compositor in one call
/// (<c>UpdateLayeredWindow</c>) as it becomes visible, so it covers the screen from its first frame, and that frame is
/// never later than one showing a change made to other windows after it; moving it costs no drawing (the compositor
/// moves it). Whatever slides past the edge of the covered area is cut off, so it never shows on a neighbouring monitor.
/// </summary>
/// <remarks>
/// <para>
/// A cover painted with GDI and made opaque (<c>SetLayeredWindowAttributes</c>) reached the screen 13–36 ms later at
/// 1080p, so the windows a switch hid right after it vanished first and the wallpaper showed in between (20 of 20
/// switches); handed over with <c>UpdateLayeredWindow</c> it took 8–22 ms, and never later than the hide (0 of 20,
/// <c>tools/Deskswap.CaptureBench coverup</c>). The call copies the picture (about 4 ms at 1080p), so the cover keeps
/// no reference to it.
/// </para>
/// <para>
/// Create, change and dispose a cover on one thread, which must call <see cref="PumpMessages"/> while it has covers
/// (Windows sends their window messages to it).
/// </para>
/// </remarks>
public sealed class ScreenCover : IDisposable
{
    private const string ClassName = "Deskswap.ScreenCover";

    private static readonly Lock s_gate = new();
    private static WNDPROC? s_windowProcedure; // Rooted for the life of the process: the class keeps pointing at it.
    private static bool s_registered;

    private readonly HWND _hwnd;
    private readonly ScreenRect _area;
    private bool _backdrop;
    private bool _hasContent; // Whether UpdateLayeredWindow gave it a picture (or black) yet: until then it can't change opacity.
    private bool _shown;
    private int _offset;
    private bool _disposed;

    private ScreenCover(HWND hwnd, ScreenRect area)
    {
        _hwnd = hwnd;
        _area = area;
    }

    /// <summary>Gets the screen area the cover is over, in physical pixels.</summary>
    public ScreenRect Area => _area;

    /// <summary>Gets a value indicating whether it shows its picture (or black) yet, rather than nothing.</summary>
    public bool IsShown => _shown;

    /// <summary>Covers the screen area a picture was taken of with that picture, above every normal window.</summary>
    /// <param name="image">The picture; it is copied, so the caller keeps its reference.</param>
    /// <param name="offset">Where it starts, as for <see cref="Slide"/>: a picture that slides in starts beside the area.</param>
    /// <param name="below">
    /// A cover to place it just under (it stays above normal windows); <see langword="null"/> puts it on top.
    /// </param>
    /// <param name="hiddenFromCapture">
    /// Whether screen captures leave it out from its first frame, so Deskswap can capture what is under it
    /// (<see cref="SetHiddenFromCapture"/> lets them see it again).
    /// </param>
    /// <returns>The cover, on screen; or <see langword="null"/> if Windows refused to create its window.</returns>
    public static ScreenCover? Show(ScreenImage image, int offset = 0, ScreenCover? below = null, bool hiddenFromCapture = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        var cover = Prepare(image.Source, offset, below, hiddenFromCapture);
        if (cover is not null && !cover.Show(image))
        {
            cover.Dispose();
            return null;
        }

        return cover;
    }

    /// <summary>Covers a screen area with plain black, above every normal window: the stage pictures move over.</summary>
    /// <param name="area">The area, in physical pixels.</param>
    /// <param name="below">A cover to place it just under; <see langword="null"/> puts it on top.</param>
    /// <returns>The backdrop, on screen; or <see langword="null"/> if Windows refused to create its window.</returns>
    public static ScreenCover? ShowBackdrop(ScreenRect area, ScreenCover? below = null)
    {
        var cover = Prepare(area, offset: 0, below, hiddenFromCapture: false);
        if (cover is not null)
        {
            cover._backdrop = true;
            if (!cover.PutBlack(255))
            {
                cover.Dispose();
                return null;
            }

            cover._shown = true;
        }

        return cover;
    }

    /// <summary>
    /// Gets a backdrop ready ahead, as <see cref="Prepare"/> does a cover: made, placed on top and given its black, but
    /// transparent until <see cref="ShowAsBackdrop"/>. Covers prepared after it go above it.
    /// </summary>
    /// <param name="area">The area, in physical pixels.</param>
    /// <returns>The backdrop, not visible yet; or <see langword="null"/> if Windows refused to create its window.</returns>
    public static ScreenCover? PrepareBackdrop(ScreenRect area)
    {
        var cover = Prepare(area);
        if (cover is not null)
        {
            cover._backdrop = true;
            if (!cover.PutBlack(0))
            {
                cover.Dispose();
                return null;
            }
        }

        return cover;
    }

    /// <summary>Shows a backdrop made with <see cref="PrepareBackdrop"/>, now.</summary>
    /// <returns><see langword="true"/> if it is on screen; <see langword="false"/> if it isn't a backdrop or already showed.</returns>
    public bool ShowAsBackdrop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_backdrop || _shown || !_hasContent)
        {
            return false;
        }

        ClipTo(_offset);
        _shown = SetAlpha(255);
        return _shown;
    }

    /// <summary>
    /// Gets a cover ready ahead of its picture: its window is made, placed and shown with nothing in it yet (a layered
    /// window isn't drawn until it is given its content), so that once the picture is there
    /// <see cref="Show(ScreenImage)"/> only has to hand it over (a slide prepares its covers while it captures the screen,
    /// design §12). Until then it changes nothing on screen or in a capture.
    /// </summary>
    /// <param name="area">The screen area it will cover, in physical pixels.</param>
    /// <param name="offset">Where it will start, as for <see cref="Slide"/>.</param>
    /// <param name="below">A cover to place it just under; <see langword="null"/> puts it on top.</param>
    /// <param name="hiddenFromCapture">Whether screen captures leave it out, as for <see cref="Show(ScreenImage, int, ScreenCover?, bool)"/>.</param>
    /// <returns>The cover, not visible yet; or <see langword="null"/> if Windows refused to create its window.</returns>
    public static unsafe ScreenCover? Prepare(ScreenRect area, int offset = 0, ScreenCover? below = null, bool hiddenFromCapture = false)
    {
        EnsureClass();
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
            return null;
        }

        var cover = new ScreenCover(hwnd, area);

        _ = WindowStyling.SetTransitionsDisabled(hwnd, disabled: true); // Appears and goes at once, never fades.
        if (hiddenFromCapture)
        {
            cover.SetHiddenFromCapture(true);
        }

        // Not drawn until UpdateLayeredWindow gives it its picture, so its first visible frame is the picture (never an
        // empty window). The picture is handed over whole: a picture sliding in starts with none of it visible.
        offset = Math.Clamp(offset, -area.Width, area.Width);
        cover._offset = offset;
        _ = PInvoke.SetWindowPos(
            hwnd,
            below is null ? HWND.HWND_TOPMOST : below._hwnd,
            area.Left + offset,
            area.Top,
            area.Width,
            area.Height,
            SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        return cover;
    }

    /// <summary>
    /// Shows a picture in a cover made with <see cref="Prepare"/>, now: clipped, then handed to the compositor, opaque,
    /// in one call.
    /// </summary>
    /// <param name="image">The picture, of the cover's area; it is copied, so the caller keeps its reference.</param>
    /// <returns>
    /// <see langword="true"/> if it is on screen; <see langword="false"/> if it already showed something, or Windows
    /// refused the picture.
    /// </returns>
    public bool Show(ScreenImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_shown || _backdrop)
        {
            return false;
        }

        ClipTo(_offset);
        if (!image.PutOn(_hwnd, alpha: 255))
        {
            return false;
        }

        _hasContent = true;
        _shown = true;
        return true;
    }

    /// <summary>
    /// Shows a picture in a cover made with <see cref="Prepare"/>, now, after moving it to where the picture starts.
    /// </summary>
    /// <param name="image">The picture, of the cover's area; it is copied, so the caller keeps its reference.</param>
    /// <param name="offset">Where it starts, as for <see cref="Slide"/>.</param>
    /// <returns>
    /// <see langword="true"/> if it is on screen; <see langword="false"/> if it already showed something, or Windows
    /// refused the picture.
    /// </returns>
    public bool Show(ScreenImage image, int offset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        offset = Math.Clamp(offset, -_area.Width, _area.Width);
        if (!_shown && !_backdrop && offset != _offset)
        {
            _offset = offset;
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

        return Show(image);
    }

    /// <summary>Gives the window plain black content of its size, at an opacity.</summary>
    /// <param name="alpha">0 (invisible, ready ahead) to 255 (opaque).</param>
    /// <returns><see langword="true"/> if Windows took it.</returns>
    private unsafe bool PutBlack(byte alpha)
    {
        var memory = PInvoke.CreateCompatibleDC(HDC.Null);
        if (memory.IsNull)
        {
            return false;
        }

        try
        {
            var info = PixelBuffer.Header(_area.Width, _area.Height);
            void* bits;
            var bitmap = PInvoke.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            if (bitmap.IsNull)
            {
                return false;
            }

            var previous = PInvoke.SelectObject(memory, bitmap);
            try
            {
                _ = PInvoke.PatBlt(memory, 0, 0, _area.Width, _area.Height, ROP_CODE.BLACKNESS);
                var size = new SIZE(_area.Width, _area.Height);
                var origin = default(System.Drawing.Point);
                var blend = Blend(alpha);
                _hasContent = PInvoke.UpdateLayeredWindow(_hwnd, HDC.Null, null, &size, memory, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
                return _hasContent;
            }
            finally
            {
                PInvoke.SelectObject(memory, previous);
                PInvoke.DeleteObject(bitmap);
            }
        }
        finally
        {
            PInvoke.DeleteDC(memory);
        }
    }

    /// <summary>Changes the opacity of the content the window already has, without handing it over again.</summary>
    private unsafe bool SetAlpha(byte alpha)
    {
        if (!_hasContent)
        {
            return false;
        }

        var blend = Blend(alpha);
        return PInvoke.UpdateLayeredWindow(_hwnd, HDC.Null, null, null, HDC.Null, null, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
    }

    /// <summary>One opacity for the whole window; the pixels' own alpha is ignored (a screen picture's is undefined).</summary>
    internal static BLENDFUNCTION Blend(byte alpha) => new()
    {
        BlendOp = (byte)PInvoke.AC_SRC_OVER,
        SourceConstantAlpha = alpha,
        AlphaFormat = 0,
    };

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
        ClipTo(offset);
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

    /// <summary>
    /// Moves the whole picture to another place on screen, uncut: unlike <see cref="Slide"/>, it may cross onto a
    /// neighbouring monitor (a desktop travelling to the other monitor in a swap).
    /// </summary>
    /// <param name="left">The left edge, in screen pixels.</param>
    /// <param name="top">The top edge, in screen pixels.</param>
    public void MoveTo(int left, int top)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = PInvoke.SetWindowPos(
            _hwnd,
            HWND.Null,
            left,
            top,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Keeps the cover out of screen captures, or lets them see it again (screenshots and recordings normally see
    /// Deskswap's windows; overview-ux.md §9).
    /// </summary>
    /// <param name="hidden">Whether captures should leave it out.</param>
    /// <returns><see langword="true"/> if Windows accepted it.</returns>
    public bool SetHiddenFromCapture(bool hidden)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return WindowStyling.SetHiddenFromCapture(_hwnd, hidden);
    }

    /// <summary>Sets how opaque the picture is.</summary>
    /// <param name="alpha">0 (invisible) to 255 (opaque).</param>
    public void SetOpacity(byte alpha)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = SetAlpha(alpha);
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
    }

    /// <summary>
    /// Cuts the window down to what is over the covered area once it is moved by <paramref name="offset"/>, in the
    /// window's own coordinates, so nothing shows on a neighbouring monitor.
    /// </summary>
    private void ClipTo(int offset)
    {
        int left = Math.Max(0, -offset);
        int right = Math.Max(left, Math.Min(_area.Width, _area.Width - offset));
        var region = PInvoke.CreateRectRgn(left, 0, right, _area.Height);
        if (!region.IsNull && PInvoke.SetWindowRgn(_hwnd, region, false) == 0)
        {
            PInvoke.DeleteObject(region); // Windows owns the region only if it was accepted.
        }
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
            case PInvoke.WM_NCHITTEST:
                return new LRESULT(PInvoke.HTTRANSPARENT); // Never in the way of the mouse.
            case PInvoke.WM_MOUSEACTIVATE:
                return new LRESULT((nint)PInvoke.MA_NOACTIVATE); // Never takes focus.
            default:
                return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
        }
    }
}

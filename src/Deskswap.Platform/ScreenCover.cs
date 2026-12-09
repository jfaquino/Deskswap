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
    private readonly ScreenRect _area;
    private ScreenImage? _image; // Null until shown, and for a backdrop (plain black).
    private bool _backdrop;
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
    /// <param name="image">The picture; the cover takes its own reference and releases it when disposed.</param>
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
        cover?.Show(image);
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
            cover.Paint();
        }

        return cover;
    }

    /// <summary>
    /// Gets a backdrop ready ahead, as <see cref="Prepare"/> does a cover: made, placed on top and painted black, but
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
            _ = PInvoke.RedrawWindow(cover._hwnd, (RECT?)null, null, REDRAW_WINDOW_FLAGS.RDW_INVALIDATE | REDRAW_WINDOW_FLAGS.RDW_UPDATENOW);
        }

        return cover;
    }

    /// <summary>Shows a backdrop made with <see cref="PrepareBackdrop"/>, now.</summary>
    /// <returns><see langword="true"/> if it is on screen; <see langword="false"/> if it isn't a backdrop or already showed.</returns>
    public bool ShowAsBackdrop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_backdrop || _shown)
        {
            return false;
        }

        Paint();
        return true;
    }

    /// <summary>
    /// Gets a cover ready ahead of its picture: its window is made, placed and put on screen fully transparent, so that
    /// once the picture is there <see cref="Show(ScreenImage)"/> only has to paint it (a slide prepares its covers while
    /// it captures the screen, design §12). A transparent cover changes nothing on screen or in a capture.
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
        lock (s_gate)
        {
            s_covers[hwnd] = cover;
        }

        _ = WindowStyling.SetTransitionsDisabled(hwnd, disabled: true); // Appears and goes at once, never fades.
        if (hiddenFromCapture)
        {
            cover.SetHiddenFromCapture(true);
        }

        // Transparent until painted, so its first visible frame is the picture (never an empty window). It is painted
        // whole before it is clipped: painting only reaches the visible part, and a picture sliding in starts with none.
        _ = PInvoke.SetLayeredWindowAttributes(hwnd, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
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

    /// <summary>Shows a picture in a cover made with <see cref="Prepare"/>, now: painted, clipped, then made opaque.</summary>
    /// <param name="image">The picture, of the cover's area; the cover takes its own reference and releases it when disposed.</param>
    /// <returns><see langword="true"/> if it is on screen; <see langword="false"/> if it already showed something.</returns>
    public bool Show(ScreenImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_shown || _backdrop)
        {
            return false;
        }

        _image = image.Retain();
        Paint();
        return true;
    }

    /// <summary>
    /// Shows a picture in a cover made with <see cref="Prepare"/>, now, after moving it to where the picture starts.
    /// </summary>
    /// <param name="image">The picture, of the cover's area; the cover takes its own reference and releases it when disposed.</param>
    /// <param name="offset">Where it starts, as for <see cref="Slide"/>.</param>
    /// <returns><see langword="true"/> if it is on screen; <see langword="false"/> if it already showed something.</returns>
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

    /// <summary>Paints the whole window now (picture or black), cuts it to the area, and makes it opaque.</summary>
    private void Paint()
    {
        // Invalidated first: a prepared cover may have been painted, with nothing to show, before it had its picture.
        _ = PInvoke.RedrawWindow(_hwnd, (RECT?)null, null, REDRAW_WINDOW_FLAGS.RDW_INVALIDATE | REDRAW_WINDOW_FLAGS.RDW_UPDATENOW);
        _ = PInvoke.GdiFlush();
        ClipTo(_offset);
        _ = PInvoke.SetLayeredWindowAttributes(_hwnd, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        _shown = true;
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
    /// Brings the covers back above each taskbar over which one sits, if the taskbar went above them. A slide covers
    /// the taskbar only when a full-screen window leaves or arrives (design §6.2); the taskbar is topmost too, and
    /// Windows brings it to the front when the window in use changes, as it does at a switch, so it would show over the
    /// moving picture. The covers are moved, not the taskbar: they are this thread's, so it takes effect at once, while
    /// moving Explorer's taskbar waited for Explorer, busy with the switch, for a few frames. Call on the covers'
    /// thread, every frame while they are on screen: it costs a few microseconds.
    /// </summary>
    /// <returns>How many taskbars had come above a cover over them.</returns>
    public static int KeepAboveTaskbars()
    {
        int raised = 0;
        foreach (var className in (string[])["Shell_TrayWnd", "Shell_SecondaryTrayWnd"])
        {
            var taskbar = HWND.Null;
            while ((taskbar = PInvoke.FindWindowEx(HWND.Null, taskbar, className, null)) != HWND.Null)
            {
                raised += RaiseAbove(taskbar) ? 1 : 0;
            }
        }

        return raised;
    }

    /// <summary>
    /// Moves the covers below a topmost window to just above it, in the order they were, if one of them is over it.
    /// </summary>
    private static bool RaiseAbove(HWND window)
    {
        if (!PInvoke.GetWindowRect(window, out var rect))
        {
            return false;
        }

        var below = new List<HWND>(); // Top to bottom.
        bool over = false;
        var next = window;
        for (int i = 0; i < 64; i++) // Only the topmost windows under it are walked: a handful.
        {
            next = PInvoke.GetWindow(next, GET_WINDOW_CMD.GW_HWNDNEXT);
            if (next == HWND.Null
                || ((WINDOW_EX_STYLE)PInvoke.GetWindowLong(next, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & WINDOW_EX_STYLE.WS_EX_TOPMOST) == 0)
            {
                break;
            }

            lock (s_gate)
            {
                if (s_covers.TryGetValue(next, out var cover) && !cover._disposed)
                {
                    below.Add(next);
                    over |= cover._shown
                        && cover._area.Left < rect.right && cover._area.Right > rect.left
                        && cover._area.Top < rect.bottom && cover._area.Bottom > rect.top;
                }
            }
        }

        if (!over)
        {
            return false;
        }

        // Each goes just above the taskbar, the top one first, so the rest go under it and their order holds.
        foreach (var cover in below)
        {
            var above = PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_HWNDPREV);
            _ = PInvoke.SetWindowPos(
                cover,
                above == HWND.Null ? HWND.HWND_TOPMOST : above,
                0,
                0,
                0,
                0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                    | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        }

        return true;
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

        _image?.Dispose();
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
                // A cover prepared ahead has nothing to paint yet (it is transparent); it is painted again once it has.
                if (cover._image is { } image)
                {
                    _ = image.DrawAt(hdc, 0, 0, cover._area.Width, cover._area.Height, 0, 0);
                }
                else if (cover._backdrop)
                {
                    _ = PInvoke.PatBlt(hdc, 0, 0, cover._area.Width, cover._area.Height, ROP_CODE.BLACKNESS);
                }
            }
        }
        finally
        {
            _ = PInvoke.EndPaint(hwnd, paint);
        }
    }
}

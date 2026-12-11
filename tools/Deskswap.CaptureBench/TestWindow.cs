using System.Runtime.InteropServices;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.CaptureBench;

/// <summary>How a test window is drawn.</summary>
internal enum TestWindowKind
{
    /// <summary>An ordinary window painted by Windows with its class brush.</summary>
    Plain,

    /// <summary>A layered window with one alpha for the whole window (like Deskswap's slide covers).</summary>
    LayeredAlpha,

    /// <summary>A layered window with one alpha of zero: on screen, but invisible.</summary>
    LayeredInvisible,

    /// <summary>A per-pixel layered window (<c>UpdateLayeredWindow</c>, like WPF windows with transparency).</summary>
    LayeredPerPixel,

    /// <summary>A layered window shown with nothing yet: invisible until <see cref="TestWindow.ShowPerPixel"/>.</summary>
    LayeredPending,
}

/// <summary>A small solid-colored topmost window, to see whether a capture includes it.</summary>
internal sealed unsafe class TestWindow : IDisposable
{
    private static readonly WNDPROC s_procedure = Procedure; // Rooted: the classes point at it.
    private static int s_classes;

    private readonly HWND _hwnd;

    public TestWindow(ScreenRect bounds, uint rgb, TestWindowKind kind, bool hiddenFromCapture)
    {
        string className = $"Deskswap.CaptureBench.{Interlocked.Increment(ref s_classes)}";
        uint colorRef = ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF); // COLORREF is 0x00BBGGRR.
        fixed (char* name = className)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = s_procedure,
                hInstance = (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value,
                hbrBackground = PInvoke.CreateSolidBrush(new COLORREF(colorRef)),
                lpszClassName = name,
            };
            if (PInvoke.RegisterClassEx(windowClass) == 0)
            {
                throw new InvalidOperationException("RegisterClassEx failed.");
            }
        }

        var exStyle = WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE
            | WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        if (kind != TestWindowKind.Plain)
        {
            exStyle |= WINDOW_EX_STYLE.WS_EX_LAYERED;
        }

        _hwnd = PInvoke.CreateWindowEx(
            exStyle, className, "Deskswap capture check", WINDOW_STYLE.WS_POPUP,
            bounds.Left, bounds.Top, bounds.Width, bounds.Height, HWND.Null, null, null, null);
        if (_hwnd.IsNull)
        {
            throw new InvalidOperationException("CreateWindowEx failed.");
        }

        if (hiddenFromCapture)
        {
            _ = PInvoke.SetWindowDisplayAffinity(_hwnd, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
        }

        if (kind is TestWindowKind.LayeredAlpha or TestWindowKind.LayeredInvisible)
        {
            _ = PInvoke.SetLayeredWindowAttributes(_hwnd, default, kind == TestWindowKind.LayeredAlpha ? (byte)255 : (byte)0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        }

        if (kind == TestWindowKind.LayeredPerPixel)
        {
            UpdateLayered(bounds, 0xFF000000 | rgb);
        }

        _ = PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        _ = PInvoke.UpdateWindow(_hwnd);
    }

    /// <summary>Gets the window's handle.</summary>
    public nint Handle => _hwnd;

    public static void Pump()
    {
        while (PInvoke.PeekMessage(out var message, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
        {
            _ = PInvoke.TranslateMessage(message);
            _ = PInvoke.DispatchMessage(message);
        }
    }

    public void Dispose() => PInvoke.DestroyWindow(_hwnd);

    /// <summary>Paints the window another color (a plain window only).</summary>
    public void Recolor(uint rgb)
    {
        uint colorRef = ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
        var dc = PInvoke.GetDC(_hwnd);
        var brush = PInvoke.CreateSolidBrush(new COLORREF(colorRef));
        var previous = PInvoke.SelectObject(dc, brush);
        _ = PInvoke.PatBlt(dc, 0, 0, 8192, 8192, ROP_CODE.PATCOPY);
        PInvoke.SelectObject(dc, previous);
        PInvoke.DeleteObject(brush);
        _ = PInvoke.ReleaseDC(_hwnd, dc);
    }

    /// <summary>Gives a <see cref="TestWindowKind.LayeredPending"/> window its content, opaque, in one <c>UpdateLayeredWindow</c>.</summary>
    public void ShowPerPixel(ScreenRect bounds, uint rgb) => UpdateLayered(bounds, 0xFF000000 | rgb);

    /// <summary>Leaves the window out of captures, or lets them see it again.</summary>
    public void SetHiddenFromCapture(bool hidden) =>
        PInvoke.SetWindowDisplayAffinity(_hwnd, hidden ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE);

    /// <summary>Hides the window or shows it again.</summary>
    public void SetVisible(bool visible) => PInvoke.ShowWindow(_hwnd, visible ? SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE : SHOW_WINDOW_CMD.SW_HIDE);

    private static LRESULT Procedure(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam) =>
        PInvoke.DefWindowProc(hwnd, message, wParam, lParam);

    private void UpdateLayered(ScreenRect bounds, uint argb)
    {
        var screen = PInvoke.GetDC(HWND.Null);
        var memory = PInvoke.CreateCompatibleDC(screen);
        var info = Gdi.Header(bounds.Width, bounds.Height);
        void* bits;
        var bitmap = PInvoke.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        new Span<uint>(bits, bounds.Width * bounds.Height).Fill(argb);
        var previous = PInvoke.SelectObject(memory, bitmap);
        var position = new System.Drawing.Point(bounds.Left, bounds.Top);
        var size = new SIZE(bounds.Width, bounds.Height);
        var origin = default(System.Drawing.Point);
        var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
        _ = PInvoke.UpdateLayeredWindow(_hwnd, screen, &position, &size, memory, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
        PInvoke.SelectObject(memory, previous);
        PInvoke.DeleteObject(bitmap);
        PInvoke.DeleteDC(memory);
        _ = PInvoke.ReleaseDC(HWND.Null, screen);
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.CaptureBench;

/// <summary>An experiment: what each step of putting up a slide cover costs, and cheaper ways to do it.</summary>
internal static unsafe class CoverProbe
{
    private const string ClassName = "Deskswap.CaptureBench.Cover";
    private static readonly WNDPROC s_procedure = Procedure;
    private static Gdi.Buffer? s_picture;
    private static ScreenRect s_area;
    private static bool s_registered;

    public static void Run(ScreenRect area, int n, Action<string, List<double>> row)
    {
        Register();
        s_area = area;
        using var picture = new Gdi.Buffer(area.Width, area.Height);
        picture.Capture(area, captureBlt: false);
        s_picture = picture;

        string[] steps = ["CreateWindowEx", "alpha 0 + affinity", "show", "paint (WM_PAINT)", "GdiFlush", "region", "alpha 255", "total"];
        var times = steps.Select(_ => new List<double>()).ToArray();
        for (int i = -3; i < n; i++)
        {
            _ = PInvoke.DwmFlush();
            var marks = new long[steps.Length];
            long start = Stopwatch.GetTimestamp();
            var hwnd = Create(area);
            marks[0] = Stopwatch.GetTimestamp();
            _ = PInvoke.SetLayeredWindowAttributes(hwnd, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            _ = PInvoke.SetWindowDisplayAffinity(hwnd, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
            marks[1] = Stopwatch.GetTimestamp();
            Show(hwnd, area);
            marks[2] = Stopwatch.GetTimestamp();
            _ = PInvoke.UpdateWindow(hwnd);
            marks[3] = Stopwatch.GetTimestamp();
            _ = PInvoke.GdiFlush();
            marks[4] = Stopwatch.GetTimestamp();
            Clip(hwnd, area);
            marks[5] = Stopwatch.GetTimestamp();
            _ = PInvoke.SetLayeredWindowAttributes(hwnd, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            marks[6] = Stopwatch.GetTimestamp();
            marks[7] = marks[6];
            Pump();
            PInvoke.DestroyWindow(hwnd);
            if (i >= 0)
            {
                long previous = start;
                for (int s = 0; s < steps.Length - 1; s++)
                {
                    times[s].Add(Stopwatch.GetElapsedTime(previous, marks[s]).TotalMilliseconds);
                    previous = marks[s];
                }

                times[^1].Add(Stopwatch.GetElapsedTime(start, marks[^1]).TotalMilliseconds);
            }
        }

        for (int s = 0; s < steps.Length; s++)
        {
            row("new window: " + steps[s], times[s]);
        }

        // The same window reused: hidden between slides, painted again each time.
        var reused = Create(area);
        _ = PInvoke.SetWindowDisplayAffinity(reused, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
        var again = new List<double>();
        for (int i = -3; i < n; i++)
        {
            _ = PInvoke.DwmFlush();
            long start = Stopwatch.GetTimestamp();
            _ = PInvoke.SetLayeredWindowAttributes(reused, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            Show(reused, area);
            _ = PInvoke.RedrawWindow(reused, null, HRGN.Null, REDRAW_WINDOW_FLAGS.RDW_INVALIDATE | REDRAW_WINDOW_FLAGS.RDW_UPDATENOW);
            _ = PInvoke.GdiFlush();
            Clip(reused, area);
            _ = PInvoke.SetLayeredWindowAttributes(reused, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            if (i >= 0)
            {
                again.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            Pump();
            _ = PInvoke.SetWindowPos(reused, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }

        PInvoke.DestroyWindow(reused);
        row("reused window: total", again);

        // Reused, but parked at 1x1 while hidden so it holds no full-size surface.
        var parked = Create(ScreenRect.FromSize(area.Left, area.Top, 1, 1));
        _ = PInvoke.SetWindowDisplayAffinity(parked, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
        var fromParked = new List<double>();
        for (int i = -3; i < n; i++)
        {
            _ = PInvoke.DwmFlush();
            long start = Stopwatch.GetTimestamp();
            _ = PInvoke.SetLayeredWindowAttributes(parked, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            Show(parked, area);
            _ = PInvoke.RedrawWindow(parked, null, HRGN.Null, REDRAW_WINDOW_FLAGS.RDW_INVALIDATE | REDRAW_WINDOW_FLAGS.RDW_UPDATENOW);
            _ = PInvoke.GdiFlush();
            Clip(parked, area);
            _ = PInvoke.SetLayeredWindowAttributes(parked, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            if (i >= 0)
            {
                fromParked.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            Pump();
            _ = PInvoke.SetWindowPos(parked, HWND.Null, area.Left, area.Top, 1, 1, SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            _ = PInvoke.SetWindowRgn(parked, HRGN.Null, false);
        }

        PInvoke.DestroyWindow(parked);
        row("reused window parked at 1x1: total", fromParked);

        // Prepared ahead (shown at alpha 0 while the picture is taken): what is left once the picture is there.
        var prepared = Create(area);
        _ = PInvoke.SetWindowDisplayAffinity(prepared, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
        var afterPrepare = new List<double>();
        for (int i = -3; i < n; i++)
        {
            _ = PInvoke.SetLayeredWindowAttributes(prepared, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            _ = PInvoke.SetWindowRgn(prepared, HRGN.Null, false);
            Show(prepared, area);
            _ = PInvoke.DwmFlush();
            long start = Stopwatch.GetTimestamp();
            _ = PInvoke.RedrawWindow(prepared, null, HRGN.Null, REDRAW_WINDOW_FLAGS.RDW_INVALIDATE | REDRAW_WINDOW_FLAGS.RDW_UPDATENOW);
            _ = PInvoke.GdiFlush();
            Clip(prepared, area);
            _ = PInvoke.SetLayeredWindowAttributes(prepared, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            if (i >= 0)
            {
                afterPrepare.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            Pump();
            _ = PInvoke.SetWindowPos(prepared, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }

        PInvoke.DestroyWindow(prepared);
        row("prepared at alpha 0: paint + clip + alpha", afterPrepare);

        // UpdateLayeredWindow: the picture handed over in one call, no WM_PAINT.
        var ulw = new List<double>();
        for (int i = -3; i < n; i++)
        {
            _ = PInvoke.DwmFlush();
            long start = Stopwatch.GetTimestamp();
            var hwnd = Create(area);
            _ = PInvoke.SetWindowDisplayAffinity(hwnd, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
            var position = new System.Drawing.Point(area.Left, area.Top);
            var size = new SIZE(area.Width, area.Height);
            var origin = default(System.Drawing.Point);
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 0 };
            _ = PInvoke.UpdateLayeredWindow(hwnd, HDC.Null, &position, &size, picture.Memory, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
            Clip(hwnd, area);
            Show(hwnd, area);
            if (i >= 0)
            {
                ulw.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            Pump();
            PInvoke.DestroyWindow(hwnd);
        }

        row("UpdateLayeredWindow, new window: total", ulw);
        s_picture = null;
    }

    private static HWND Create(ScreenRect area) => PInvoke.CreateWindowEx(
        WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE
            | WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED,
        ClassName, "Deskswap capture bench cover", WINDOW_STYLE.WS_POPUP,
        area.Left, area.Top, area.Width, area.Height, HWND.Null, null, null, null);

    private static void Show(HWND hwnd, ScreenRect area) => PInvoke.SetWindowPos(
        hwnd, HWND.HWND_TOPMOST, area.Left, area.Top, area.Width, area.Height,
        SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);

    private static void Clip(HWND hwnd, ScreenRect area)
    {
        var region = PInvoke.CreateRectRgn(0, 0, area.Width, area.Height);
        if (PInvoke.SetWindowRgn(hwnd, region, false) == 0)
        {
            PInvoke.DeleteObject(region);
        }
    }

    private static void Pump() => TestWindow.Pump();

    private static void Register()
    {
        if (s_registered)
        {
            return;
        }

        fixed (char* name = ClassName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = s_procedure,
                hInstance = (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value,
                lpszClassName = name,
            };
            _ = PInvoke.RegisterClassEx(windowClass);
        }

        s_registered = true;
    }

    private static LRESULT Procedure(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == PInvoke.WM_PAINT && s_picture is { } picture)
        {
            var hdc = PInvoke.BeginPaint(hwnd, out var paint);
            var info = Gdi.Header(s_area.Width, s_area.Height);
            _ = PInvoke.StretchDIBits(hdc, 0, 0, s_area.Width, s_area.Height, 0, 0, s_area.Width, s_area.Height, picture.Bits, &info, DIB_USAGE.DIB_RGB_COLORS, ROP_CODE.SRCCOPY);
            _ = PInvoke.EndPaint(hwnd, paint);
            return default;
        }

        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }
}

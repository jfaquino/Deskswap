using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>
/// Design §6.5: the window behind the overview button is never seen. The test's window is cloaked before it is shown, so
/// nothing appears on screen even when a test fails, and it gets no taskbar button.
/// </summary>
public sealed unsafe class TaskbarTabPlaceTests : IDisposable
{
    private readonly WNDPROC _procedure; // Kept alive for as long as Windows may call it.
    private readonly List<RECT> _places = [];
    private readonly HWND _window;

    public TaskbarTabPlaceTests()
    {
        _procedure = OnMessage;
        string name = $"DeskswapTest{Guid.NewGuid():N}";
        fixed (char* className = name)
        {
            var windowClass = new WNDCLASSEXW { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = _procedure, lpszClassName = className };
            Assert.NotEqual(0, PInvoke.RegisterClassEx(windowClass));
        }

        _window = PInvoke.CreateWindowEx(
            (WINDOW_EX_STYLE)TaskbarTab.ExtendedStyle, name, name, (WINDOW_STYLE)TaskbarTab.Style, 0, 0, 400, 300, HWND.Null, null, null, null);
        Assert.False(_window.IsNull);
        Assert.True(WindowStyling.SetCloaked(_window, cloaked: true));
    }

    public void Dispose() => PInvoke.DestroyWindow(_window);

    [Fact]
    public void The_window_is_on_no_screen_from_the_moment_it_is_shown()
    {
        TaskbarTab.ShowMinimized(_window, MainMonitor());

        Assert.True(PInvoke.IsWindowVisible(_window));
        Assert.True(PInvoke.IsIconic(_window));
        AssertNeverSeen();
    }

    [Fact]
    public void It_stays_out_of_sight_when_it_is_moved_or_shown_again()
    {
        TaskbarTab.ShowMinimized(_window, MainMonitor());

        PInvoke.SetWindowPos(_window, HWND.Null, 100, 100, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
        PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_HIDE);
        PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);

        AssertNeverSeen();
    }

    [Fact]
    public void Its_normal_place_stays_on_its_monitor_which_decides_its_taskbar()
    {
        var monitor = MainMonitor();
        TaskbarTab.ShowMinimized(_window, monitor);

        var placement = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        Assert.True(PInvoke.GetWindowPlacement(_window, ref placement));
        Assert.InRange(placement.rcNormalPosition.left, monitor.Left, monitor.Right);
        Assert.InRange(placement.rcNormalPosition.top, monitor.Top, monitor.Bottom);
    }

    private static ScreenRect MainMonitor() =>
        ScreenRect.FromSize(0, 0, PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN), PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN));

    private void AssertNeverSeen()
    {
        Assert.NotEmpty(_places);
        Assert.All(_places, place => Assert.True(PInvoke.MonitorFromRect(place, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).IsNull, $"on a screen at {place.left},{place.top}"));
        Assert.True(PInvoke.GetWindowRect(_window, out var now));
        Assert.True(PInvoke.MonitorFromRect(now, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).IsNull, $"on a screen at {now.left},{now.top}");
    }

    private LRESULT OnMessage(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        TaskbarTab.KeepOffScreen(window, (int)message, lParam);
        if (message == PInvoke.WM_WINDOWPOSCHANGED && PInvoke.IsWindowVisible(window) && PInvoke.GetWindowRect(window, out var place))
        {
            _places.Add(place); // Every place it had while visible, not just the last.
        }

        return PInvoke.DefWindowProc(window, message, wParam, lParam);
    }
}

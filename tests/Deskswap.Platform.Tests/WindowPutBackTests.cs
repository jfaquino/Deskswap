using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>
/// Design §4: a window that comes back with its monitor is put back where it was, restored if Windows minimized it
/// when the monitor went away. The windows here are the test's own, off screen.
/// </summary>
public sealed class WindowPutBackTests : IDisposable
{
    private static readonly ScreenRect Where = ScreenRect.FromSize(-20000, -20000, 120, 90);
    private readonly List<HWND> _windows = [];
    private readonly MonitorLayout _layout = MonitorLayout.Capture();

    [Fact]
    public void A_window_Windows_minimized_comes_back_restored_where_it_was()
    {
        var window = Create();
        var before = WindowOperations.ReadPlacement((nint)window.Handle, _layout.Primary);
        Assert.Equal(new WindowPlacement(Where, WindowShowState.Normal), before);

        // What Windows does when the monitor goes away, then Deskswap hiding it with its desktop.
        MoveRestorePosition(window, Where.Offset(-1500, 0));
        PInvoke.ShowWindow(Handle(window), SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
        PInvoke.ShowWindow(Handle(window), SHOW_WINDOW_CMD.SW_HIDE);
        Assert.True(PInvoke.IsIconic(Handle(window)));

        var restored = WindowOperations.PutBack(window, before!.Value, _layout.Primary, _layout);

        Assert.True(restored);
        Assert.True(PumpUntil(() => !PInvoke.IsIconic(Handle(window)) && Rect(window) == Where));
    }

    [Fact]
    public void A_window_Windows_moved_comes_back_where_it_was_and_stays_hidden()
    {
        var window = Create();
        var before = WindowOperations.ReadPlacement((nint)window.Handle, _layout.Primary);
        PInvoke.ShowWindow(Handle(window), SHOW_WINDOW_CMD.SW_HIDE);
        PInvoke.SetWindowPos(Handle(window), HWND.Null, -21500, -20000, 120, 90, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

        var restored = WindowOperations.PutBack(window, before!.Value, _layout.Primary, _layout);

        Assert.False(restored);
        Assert.True(PumpUntil(() => Rect(window) == Where));
        Assert.False(WindowInspector.IsVisible((nint)window.Handle)); // Shown with the rest of its desktop.
    }

    [Fact]
    public void A_window_comes_back_exactly_where_it_was_even_where_its_restore_position_would_be_nudged()
    {
        var window = Create();
        var before = new WindowPlacement(Where.Offset(-7, 0), WindowShowState.Normal); // Its invisible border off screen.
        PInvoke.ShowWindow(Handle(window), SHOW_WINDOW_CMD.SW_HIDE);

        WindowOperations.PutBack(window, before, _layout.Primary, _layout);

        Assert.True(PumpUntil(() => Rect(window) == before.Bounds));
    }

    [Fact]
    public void A_window_that_was_minimized_stays_minimized()
    {
        var window = Create();
        PInvoke.ShowWindow(Handle(window), SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
        var before = WindowOperations.ReadPlacement((nint)window.Handle, _layout.Primary);
        Assert.Equal(WindowShowState.Minimized, before!.Value.State);
        PInvoke.ShowWindow(Handle(window), SHOW_WINDOW_CMD.SW_HIDE);

        var restored = WindowOperations.PutBack(window, before.Value, _layout.Primary, _layout);

        Assert.False(restored);
        Assert.True(PInvoke.IsIconic(Handle(window)));
        Assert.False(WindowInspector.IsVisible((nint)window.Handle));
    }

    [Fact]
    public void A_visible_window_is_left_to_be_moved_as_travel_does()
    {
        var window = Create();
        var before = WindowOperations.ReadPlacement((nint)window.Handle, _layout.Primary);

        Assert.Null(WindowOperations.PutBack(window, before!.Value, _layout.Primary, _layout));
    }

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            PInvoke.DestroyWindow(window);
        }
    }

    private static HWND Handle(WindowId window) => new((nint)window.Handle);

    private static ScreenRect Rect(WindowId window)
    {
        PInvoke.GetWindowRect(Handle(window), out var rect);
        return new ScreenRect(rect.left, rect.top, rect.right, rect.bottom);
    }

    private void MoveRestorePosition(WindowId window, ScreenRect bounds)
    {
        var placement = new WINDOWPLACEMENT { length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        Assert.True(PInvoke.GetWindowPlacement(Handle(window), ref placement));
        int dx = _layout.Primary.WorkArea.Left - _layout.Primary.Bounds.Left;
        int dy = _layout.Primary.WorkArea.Top - _layout.Primary.Bounds.Top;
        placement.rcNormalPosition = new RECT(bounds.Left - dx, bounds.Top - dy, bounds.Right - dx, bounds.Bottom - dy);
        placement.showCmd = SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE;
        Assert.True(PInvoke.SetWindowPlacement(Handle(window), in placement));
    }

    /// <summary>Runs this thread's messages (its windows' posted shows and moves) until a condition holds.</summary>
    private static bool PumpUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                return false;
            }

            while (PInvoke.PeekMessage(out var message, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                PInvoke.TranslateMessage(message);
                PInvoke.DispatchMessage(message);
            }

            Thread.Sleep(10);
        }

        return true;
    }

    /// <summary>Creates a visible window that can be minimized, off screen, with no taskbar button.</summary>
    private unsafe WindowId Create()
    {
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
            "STATIC",
            "Deskswap put-back test",
            WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_MINIMIZEBOX,
            Where.Left,
            Where.Top,
            Where.Width,
            Where.Height,
            HWND.Null,
            null,
            null,
            null);
        Assert.False(hwnd.IsNull);
        _windows.Add(hwnd);
        Assert.True(WindowInspector.TryGetId((nint)hwnd.Value, out var id));
        return id;
    }
}

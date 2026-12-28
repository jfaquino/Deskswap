using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>Changes real windows: hide, show, move between monitors, focus.</summary>
/// <remarks>
/// Hide and show use <c>ShowWindowAsync</c> so a hung application can never block Deskswap.
/// </remarks>
public static class WindowOperations
{
    /// <summary>Hides a window.</summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> if the request was posted.</returns>
    public static bool Hide(WindowId window) =>
        PInvoke.ShowWindowAsync(new HWND((nint)window.Handle), SHOW_WINDOW_CMD.SW_HIDE);

    /// <summary>Shows a window in its current state (minimized stays minimized) without activating it.</summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> if the request was posted.</returns>
    public static bool Show(WindowId window) =>
        PInvoke.ShowWindowAsync(new HWND((nint)window.Handle), SHOW_WINDOW_CMD.SW_SHOWNA);

    /// <summary>
    /// Turns off Windows' own animation (a short fade) when a window is shown or hidden, or turns it back on. The slide
    /// animation turns it off for the windows a switch hides and shows, so the new desktop it captures has landed.
    /// </summary>
    /// <remarks>
    /// Turning it back on assumes the app hadn't turned it off itself, which apps rarely do. Works on other apps'
    /// windows too.
    /// </remarks>
    /// <param name="window">The window.</param>
    /// <param name="disabled">Whether to turn the animation off.</param>
    /// <returns><see langword="true"/> if Windows accepted it.</returns>
    public static bool SetTransitionsDisabled(WindowId window, bool disabled) =>
        WindowStyling.SetTransitionsDisabled((nint)window.Handle, disabled);

    /// <summary>Restores a minimized window.</summary>
    /// <param name="window">The window handle.</param>
    /// <returns><see langword="true"/> if the request was posted.</returns>
    public static bool Restore(nint window) =>
        PInvoke.ShowWindowAsync(new HWND(window), SHOW_WINDOW_CMD.SW_RESTORE);

    /// <summary>Sorts windows by their current place in the z-order, top-most first.</summary>
    /// <param name="windows">The windows.</param>
    /// <returns>The windows, top-most first; windows that no longer exist come last.</returns>
    public static IReadOnlyList<WindowId> TopMostFirst(IEnumerable<WindowId> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var position = WindowInspector.EnumerateTopLevel()
            .Select((handle, index) => (handle, index))
            .ToDictionary(x => x.handle, x => x.index);
        return [.. windows.OrderBy(w => position.GetValueOrDefault((nint)w.Handle, int.MaxValue))];
    }

    /// <summary>
    /// Shows windows on top of all others without activating them, in the given order: each window lands on top
    /// of the previous one, so pass them bottom-most first to rebuild a stack.
    /// </summary>
    /// <remarks>
    /// Windows places every window it shows on top, and asynchronous calls may run in any order, so this uses
    /// synchronous calls: each waits for the window's app. A window that isn't responding gets the asynchronous
    /// <see cref="Show"/> instead, so a hung application can never block Deskswap. For recovery and "Show all windows";
    /// a switch uses <see cref="StackingAnchors"/>, which waits for no app.
    /// </remarks>
    /// <param name="bottomMostFirst">The windows, bottom-most first.</param>
    /// <returns>The number of windows shown or posted.</returns>
    public static int ShowStacked(IEnumerable<WindowId> bottomMostFirst)
    {
        ArgumentNullException.ThrowIfNull(bottomMostFirst);
        int shown = 0;
        foreach (var window in bottomMostFirst)
        {
            var hwnd = new HWND((nint)window.Handle);
            bool ok = PInvoke.IsHungAppWindow(hwnd)
                ? PInvoke.ShowWindowAsync(hwnd, SHOW_WINDOW_CMD.SW_SHOWNA)
                : PInvoke.SetWindowPos(
                    hwnd,
                    HWND.Null, // HWND_TOP
                    0,
                    0,
                    0,
                    0,
                    SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
                        | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
            shown += ok ? 1 : 0;
        }

        return shown;
    }

    /// <summary>
    /// Moves a window from one monitor to another, keeping its relative position (design §3.5). Maximized and
    /// minimized windows keep their state on the new monitor.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="from">The monitor the window is on.</param>
    /// <param name="to">The monitor to move it to.</param>
    /// <param name="primary">The primary monitor (needed to convert placement coordinates).</param>
    /// <param name="bounds">
    /// Where to put it instead, for a maximized or minimized window when it is restored. Ignored if it isn't on
    /// <paramref name="to"/>, whose size may have changed since.
    /// </param>
    /// <returns><see langword="true"/> if the window was moved.</returns>
    public static bool Relocate(WindowId window, DisplayMonitor from, DisplayMonitor to, DisplayMonitor primary, ScreenRect? bounds = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(primary);

        bounds = bounds?.Intersect(to.WorkArea) is null ? null : bounds;
        var hwnd = new HWND((nint)window.Handle);
        if (PInvoke.IsZoomed(hwnd) || PInvoke.IsIconic(hwnd))
        {
            return RelocateByPlacement(hwnd, from, to, primary, bounds);
        }

        if (!PInvoke.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var moved = bounds ?? WindowGeometry.Relocate(MonitorLayout.ToScreenRect(rect), from.WorkArea, to.WorkArea);
        return PInvoke.SetWindowPos(
            hwnd,
            HWND.Null,
            moved.Left,
            moved.Top,
            moved.Width,
            moved.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }

    /// <summary>Brings a window to the front and gives it keyboard focus.</summary>
    /// <remarks>
    /// When Windows lets Deskswap change the foreground window (it usually does, right after the user's shortcut), that
    /// only posts the change to the apps, so nothing waits. Otherwise Deskswap borrows the foreground thread's input
    /// state briefly, which waits for the app in front to let go.
    /// </remarks>
    /// <param name="window">The window handle.</param>
    /// <returns>How it went.</returns>
    public static FocusResult Focus(nint window)
    {
        var target = new HWND(window);

        // On top without waiting for its app; becoming the foreground window raises it too, but only if allowed. Its owned
        // windows (dialogs) and owner come along, so a dialog stays above the window it belongs to (design §7).
        PInvoke.SetWindowPos(target, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
            | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
        // Its return value says whether Windows allowed it. Don't check GetForegroundWindow afterwards: for another
        // process's window it only changes once that app handles the activation, so it would still show the old one.
        if (PInvoke.SetForegroundWindow(target))
        {
            return FocusResult.Direct;
        }

        var foreground = PInvoke.GetForegroundWindow();
        uint foregroundThread = foreground == HWND.Null ? 0 : PInvoke.GetWindowThreadProcessId(foreground);
        uint currentThread = PInvoke.GetCurrentThreadId();

        // Windows only lets the foreground thread change the foreground window; borrow its input state briefly.
        bool attached = foregroundThread != 0 && foregroundThread != currentThread
            && PInvoke.AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            return PInvoke.SetForegroundWindow(target) ? FocusResult.Attached : FocusResult.Failed;
        }
        finally
        {
            if (attached)
            {
                PInvoke.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    /// <summary>
    /// Moves a maximized or minimized window by editing its restore rectangle. Placement rectangles use workspace
    /// coordinates, which are offset from screen coordinates by the primary monitor's taskbar.
    /// </summary>
    private static bool RelocateByPlacement(HWND hwnd, DisplayMonitor from, DisplayMonitor to, DisplayMonitor primary, ScreenRect? bounds)
    {
        var placement = new WINDOWPLACEMENT { length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!PInvoke.GetWindowPlacement(hwnd, ref placement))
        {
            return false;
        }

        var (dx, dy) = WorkspaceOffset(primary);
        var normal = MonitorLayout.ToScreenRect(placement.rcNormalPosition).Offset(dx, dy);
        var moved = (bounds ?? WindowGeometry.Relocate(normal, from.WorkArea, to.WorkArea)).Offset(-dx, -dy);

        placement.rcNormalPosition = new RECT(moved.Left, moved.Top, moved.Right, moved.Bottom);

        // Update only the restore rectangle; keep the current visibility and state, and never activate.
        bool visible = PInvoke.IsWindowVisible(hwnd);
        bool maximized = PInvoke.IsZoomed(hwnd);
        placement.showCmd = !visible ? SHOW_WINDOW_CMD.SW_HIDE
            : maximized ? SHOW_WINDOW_CMD.SW_SHOWNA
            : SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE;
        if (!PInvoke.SetWindowPlacement(hwnd, in placement))
        {
            return false;
        }

        // Re-applying "maximized" does not move a window that is already maximized, so move it while it stays
        // maximized: same overhang around the work area, on the target monitor.
        return !maximized || MoveMaximized(hwnd, from, to);
    }

    /// <summary>Reads where a window is and how it is shown.</summary>
    /// <param name="window">The window handle.</param>
    /// <param name="primary">The primary monitor (needed to convert placement coordinates).</param>
    /// <returns>The placement, or <see langword="null"/> if the window is gone.</returns>
    public static WindowPlacement? ReadPlacement(nint window, DisplayMonitor primary)
    {
        ArgumentNullException.ThrowIfNull(primary);
        var hwnd = new HWND(window);
        var placement = new WINDOWPLACEMENT { length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!PInvoke.GetWindowPlacement(hwnd, ref placement))
        {
            return null;
        }

        var state = PInvoke.IsIconic(hwnd) ? WindowShowState.Minimized
            : PInvoke.IsZoomed(hwnd) ? WindowShowState.Maximized
            : WindowShowState.Normal;
        ScreenRect bounds;
        if (state == WindowShowState.Normal)
        {
            // Where it is, not its restore position: a snapped window is shown normally somewhere else than that.
            if (!PInvoke.GetWindowRect(hwnd, out var rect))
            {
                return null;
            }

            bounds = MonitorLayout.ToScreenRect(rect);
        }
        else
        {
            var (dx, dy) = WorkspaceOffset(primary);
            bounds = MonitorLayout.ToScreenRect(placement.rcNormalPosition).Offset(dx, dy);
        }

        return new WindowPlacement(bounds, state, (placement.flags & WINDOWPLACEMENT_FLAGS.WPF_RESTORETOMAXIMIZED) != 0);
    }

    /// <summary>
    /// Puts a hidden window back as it was before its monitor was disconnected (design §4): where it was, and restored
    /// if Windows minimized it when the monitor went away. It stays hidden unless it has to be restored: a minimized
    /// window can't be restored without being shown, so it is shown now without being activated, ahead of the rest of
    /// its desktop.
    /// </summary>
    /// <param name="window">The window, hidden.</param>
    /// <param name="before">Where it was.</param>
    /// <param name="to">The monitor it was on, back now.</param>
    /// <param name="layout">The monitors now.</param>
    /// <returns>
    /// Whether it was restored from minimized, or <see langword="null"/> if it wasn't put back (it's visible or gone):
    /// move it as any window that travels instead.
    /// </returns>
    public static bool? PutBack(WindowId window, WindowPlacement before, DisplayMonitor to, MonitorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(layout);
        var hwnd = new HWND((nint)window.Handle);
        var placement = new WINDOWPLACEMENT { length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (PInvoke.IsWindowVisible(hwnd) || !PInvoke.GetWindowPlacement(hwnd, ref placement))
        {
            return null;
        }

        var now = PInvoke.IsIconic(hwnd) ? WindowShowState.Minimized
            : PInvoke.IsZoomed(hwnd) ? WindowShowState.Maximized
            : WindowShowState.Normal;
        var repair = WindowPlacements.Repair(before, now);
        var movedFrom = repair.MoveMaximized ? layout.MonitorOf(hwnd) : null;

        var (dx, dy) = WorkspaceOffset(layout.Primary);
        var bounds = before.Bounds.Offset(-dx, -dy);
        placement.rcNormalPosition = new RECT(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        placement.flags = before.IsMaximized
            ? placement.flags | WINDOWPLACEMENT_FLAGS.WPF_RESTORETOMAXIMIZED
            : placement.flags & ~WINDOWPLACEMENT_FLAGS.WPF_RESTORETOMAXIMIZED;
        placement.showCmd = SHOW_WINDOW_CMD.SW_HIDE; // A hidden normal window moves there; nothing is shown.
        if (!PInvoke.SetWindowPlacement(hwnd, in placement))
        {
            return null;
        }

        // Re-applying the restore position doesn't move a maximized window; move it while it stays maximized.
        if (movedFrom is not null && movedFrom != to)
        {
            MoveMaximized(hwnd, movedFrom, to);
        }

        // Restored where its restore position now says, maximized again if it was.
        if (repair.Unminimize)
        {
            PInvoke.ShowWindowAsync(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        }

        // A window shown normally is also moved exactly there: Windows nudges a restore position that overhangs the
        // screen (a window flush with the left edge has its invisible border off it), and an app that keeps its own
        // restore position (WinForms does) would put it elsewhere. Hidden, it stays hidden.
        if (before.State == WindowShowState.Normal)
        {
            PInvoke.SetWindowPos(
                hwnd,
                HWND.Null,
                before.Bounds.Left,
                before.Bounds.Top,
                before.Bounds.Width,
                before.Bounds.Height,
                SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER
                    | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
        }

        return repair.Unminimize;
    }

    /// <summary>
    /// Gets the offset of workspace coordinates (used by window placements) from screen coordinates: the primary
    /// monitor's taskbar, when it is on the top or left.
    /// </summary>
    private static (int Dx, int Dy) WorkspaceOffset(DisplayMonitor primary) =>
        (primary.WorkArea.Left - primary.Bounds.Left, primary.WorkArea.Top - primary.Bounds.Top);

    private static bool MoveMaximized(HWND hwnd, DisplayMonitor from, DisplayMonitor to)
    {
        if (!PInvoke.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var current = MonitorLayout.ToScreenRect(rect);
        return PInvoke.SetWindowPos(
            hwnd,
            HWND.Null,
            to.WorkArea.Left + (current.Left - from.WorkArea.Left),
            to.WorkArea.Top + (current.Top - from.WorkArea.Top),
            current.Width + (to.WorkArea.Width - from.WorkArea.Width),
            current.Height + (to.WorkArea.Height - from.WorkArea.Height),
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }
}

/// <summary>How <see cref="WindowOperations.Focus"/> went, for the log (design §12).</summary>
public enum FocusResult
{
    /// <summary>Windows let Deskswap set the foreground window; nothing waited.</summary>
    Direct,

    /// <summary>
    /// Windows refused at first, so Deskswap borrowed the foreground thread's input state, which waits for the app in
    /// front.
    /// </summary>
    Attached,

    /// <summary>Windows refused even then.</summary>
    Failed,
}

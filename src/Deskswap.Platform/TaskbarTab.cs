using System.Runtime.InteropServices;
using Deskswap.Core;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>What a message to a window that is only a taskbar button says.</summary>
public enum TaskbarTabSignal
{
    /// <summary>Nothing about its button.</summary>
    None,

    /// <summary>The button was clicked, or chosen with the keyboard: Windows asks the window to open or to minimize.</summary>
    Clicked,

    /// <summary>
    /// The window came to the front from another app's. It comes with every click, a millisecond from
    /// <see cref="Clicked"/>, but sometimes alone: at the first click with an administrator's window in front.
    /// </summary>
    Activated,

    /// <summary>Windows asks whether the minimized window may open. Answer 0 for no.</summary>
    OpenAsked,

    /// <summary>The window is asked to close, as from its button's menu.</summary>
    CloseAsked,

    /// <summary>There is a new taskbar, as after Explorer restarted: the button must be added again.</summary>
    TaskbarCreated,
}

/// <summary>
/// The taskbar button of a window that never opens (design §6.5). The window is minimized and has
/// <c>WS_EX_NOACTIVATE</c>, so Windows gives it no button and leaves it out of <c>Alt+Tab</c> and Task View;
/// <c>ITaskbarList.AddTab</c> then adds the button.
/// </summary>
public static class TaskbarTab
{
    /// <summary>The window's style: a caption, a system menu and a minimize box, without which its button can't be clicked twice.</summary>
    public const int Style = 0x00CA0000;

    /// <summary>The window's extended style: <c>WS_EX_NOACTIVATE</c>.</summary>
    public const int ExtendedStyle = 0x08000000;

    /// <summary>Where Windows parks other minimized windows, in both directions.</summary>
    private const int Parked = -32000;

    private const uint RestoreCommand = 0xF120; // SC_RESTORE
    private const uint MinimizeCommand = 0xF020; // SC_MINIMIZE
    private const string ExplorerSettings = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static readonly uint TaskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");

    /// <summary>
    /// Gets a value indicating whether the user chose "Taskbar where window is open" for the buttons on several monitors.
    /// The registry value isn't documented; without it, Windows shows every button on every taskbar.
    /// </summary>
    public static bool ShowsOwnWindowsOnly
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ExplorerSettings);
                return key?.GetValue("MMTaskbarMode") is 2;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
            {
                return false; // One button on the main taskbar always works.
            }
        }
    }

    /// <summary>Puts the window on a monitor, minimized, without bringing it to the front. Its button goes to that monitor's taskbar.</summary>
    /// <param name="window">The window.</param>
    /// <param name="area">The monitor's bounds.</param>
    public static void ShowMinimized(nint window, ScreenRect area)
    {
        var hwnd = new HWND(window);
        PInvoke.SetWindowPos(
            hwnd,
            HWND.Null,
            area.Left + (area.Width / 4),
            area.Top + (area.Height / 4),
            area.Width / 2,
            area.Height / 2,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
        PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
    }

    /// <summary>
    /// Keeps the minimized window off every screen. Call it with each message, before Windows handles it. Windows parks
    /// other minimized windows out of sight, but gives one with <c>WS_EX_NOACTIVATE</c> a place at the bottom of the main
    /// monitor, where its title bar shows. Changing the place as Windows asks about it means it never shows, not even
    /// for a frame. Its normal place, which decides the taskbar its button is on, stays on its monitor.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The message number.</param>
    /// <param name="lParam">Its second parameter.</param>
    public static unsafe void KeepOffScreen(nint window, int message, nint lParam)
    {
        if ((uint)message != PInvoke.WM_WINDOWPOSCHANGING || lParam == 0 || !PInvoke.IsIconic(new HWND(window)))
        {
            return;
        }

        var position = (WINDOWPOS*)lParam;
        position->x = Parked;
        position->y = Parked;
    }

    /// <summary>Sets the window's icons, which its button shows.</summary>
    /// <param name="window">The window.</param>
    /// <param name="large">The large icon (an <c>HICON</c>), which must outlive the window.</param>
    /// <param name="small">The small one.</param>
    public static void SetIcons(nint window, nint large, nint small)
    {
        PInvoke.SendMessage(new HWND(window), PInvoke.WM_SETICON, PInvoke.ICON_BIG, large);
        PInvoke.SendMessage(new HWND(window), PInvoke.WM_SETICON, PInvoke.ICON_SMALL, small);
    }

    /// <summary>Gets the scale of the monitor a window is on.</summary>
    /// <param name="window">The window.</param>
    /// <returns>1 at 96 dots per inch.</returns>
    public static double ScaleOf(nint window) =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393) && PInvoke.GetDpiForWindow(new HWND(window)) is not 0 and var dpi ? dpi / 96.0 : 1;

    /// <summary>Adds the window's button to the taskbar.</summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="false"/> if there is no taskbar to take it.</returns>
    public static bool Add(nint window) => WithTaskbar(taskbar => taskbar.AddTab(new HWND(window)));

    /// <summary>Removes the window's button.</summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="false"/> if there is no taskbar.</returns>
    public static bool Remove(nint window) => WithTaskbar(taskbar => taskbar.DeleteTab(new HWND(window)));

    /// <summary>Reads a message to the window.</summary>
    /// <param name="message">The message number.</param>
    /// <param name="wParam">Its first parameter.</param>
    /// <param name="lParam">Its second parameter.</param>
    /// <returns>What it says.</returns>
    public static TaskbarTabSignal Read(int message, nint wParam, nint lParam) => (uint)message switch
    {
        PInvoke.WM_SYSCOMMAND => ((uint)wParam & 0xFFF0) is RestoreCommand or MinimizeCommand ? TaskbarTabSignal.Clicked : TaskbarTabSignal.None,

        // The second parameter names the window that was in front only if it is this thread's own: then Windows passed the
        // focus on when that one closed, and nobody clicked.
        PInvoke.WM_ACTIVATE => (wParam & 0xFFFF) != 0 && lParam == 0 ? TaskbarTabSignal.Activated : TaskbarTabSignal.None,
        PInvoke.WM_QUERYOPEN => TaskbarTabSignal.OpenAsked,
        PInvoke.WM_CLOSE => TaskbarTabSignal.CloseAsked,
        var other when other != 0 && other == TaskbarCreated => TaskbarTabSignal.TaskbarCreated,
        _ => TaskbarTabSignal.None,
    };

    private static bool WithTaskbar(Action<ITaskbarList> action)
    {
        ITaskbarList? taskbar = null;
        try
        {
            taskbar = (ITaskbarList)new TaskbarList();
            taskbar.HrInit();
            action(taskbar);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (taskbar is not null)
            {
                Marshal.ReleaseComObject(taskbar);
            }
        }
    }
}

using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>Asks the taskbar about a tray icon.</summary>
public static partial class TrayIconCheck
{
    /// <summary>Tells whether the taskbar has an icon, on it or among the hidden ones.</summary>
    /// <param name="window">The window the icon was added with.</param>
    /// <param name="id">The icon's id.</param>
    /// <returns><see langword="false"/> if the taskbar doesn't know it, or isn't there.</returns>
    public static bool IsInTaskbar(nint window, uint id)
    {
        var icon = new IconIdentifier { Size = (uint)Marshal.SizeOf<IconIdentifier>(), Window = window, Id = id };
        return GetRect(in icon, out _) >= 0;
    }

    /// <summary>
    /// Lets the taskbar tell an icon's window that it is new, as after Explorer crashed, so the icon is added again.
    /// Windows otherwise keeps that message from an app that runs as administrator, since Explorer doesn't.
    /// </summary>
    /// <param name="window">The window the icon was added with.</param>
    /// <returns><see langword="false"/> if Windows refused.</returns>
    public static bool AllowTaskbarCreated(nint window) =>
        PInvoke.RegisterWindowMessage("TaskbarCreated") is not 0 and var message
        && PInvoke.ChangeWindowMessageFilterEx((HWND)window, message, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);

    // By hand: CsWin32 makes this function and its structure only for a fixed CPU architecture, and Deskswap is AnyCPU.
    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetRect(in IconIdentifier icon, out IconRect rect);

    /// <summary><c>NOTIFYICONIDENTIFIER</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }

    /// <summary><c>RECT</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IconRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

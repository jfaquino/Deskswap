using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.System.StationsAndDesktops;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>What a window message says about the end of the Windows session.</summary>
public enum SessionEndSignal
{
    /// <summary>The message isn't about it.</summary>
    None,

    /// <summary><c>WM_QUERYENDSESSION</c>: Windows asks whether the session may end. Answer 1 for yes.</summary>
    Query,

    /// <summary><c>WM_ENDSESSION</c> with <see langword="true"/>: it ends; the process may be terminated once the message is answered.</summary>
    Ended,

    /// <summary><c>WM_ENDSESSION</c> with <see langword="false"/>: it was cancelled.</summary>
    Cancelled,
}

/// <summary>
/// The end of the Windows session (design §8.5): signing out, shutting down, or the Restart Manager closing apps for
/// an installer.
/// </summary>
public static class SessionEndSignals
{
    /// <summary>The highest level an app may use: such processes are asked first (ordinary apps are at 0x280).</summary>
    private const uint FirstLevel = 0x3FF;

    /// <summary>The lowest level an app may use: such processes are ended last.</summary>
    private const uint LastLevel = 0x100;

    /// <summary>Asks Windows to tell this process before ordinary apps that the session is ending.</summary>
    /// <returns>0, or the Win32 error code.</returns>
    public static int AskToBeFirst() => SetLevel(FirstLevel);

    /// <summary>Asks Windows to end this process after ordinary apps.</summary>
    /// <returns>0, or the Win32 error code.</returns>
    public static int AskToBeLast() => SetLevel(LastLevel);

    /// <summary>Reads a window message. Windows sends these to top-level windows only, never to message-only ones.</summary>
    /// <param name="message">The message number.</param>
    /// <param name="wParam">Its first parameter.</param>
    /// <returns>What it says.</returns>
    public static SessionEndSignal Read(int message, nint wParam) => (uint)message switch
    {
        PInvoke.WM_QUERYENDSESSION => SessionEndSignal.Query,
        PInvoke.WM_ENDSESSION => wParam != 0 ? SessionEndSignal.Ended : SessionEndSignal.Cancelled,
        _ => SessionEndSignal.None,
    };

    /// <summary>Says why the session ends, for the log.</summary>
    /// <param name="lParam">The message's second parameter: flags that can be combined.</param>
    /// <returns>The reason.</returns>
    public static string DescribeReason(nint lParam)
    {
        uint flags = unchecked((uint)lParam);
        string reason = (flags & PInvoke.ENDSESSION_CLOSEAPP) != 0 ? "an installer closing apps"
            : (flags & PInvoke.ENDSESSION_LOGOFF) != 0 ? "sign-out"
            : "shutdown or restart";
        return (flags & PInvoke.ENDSESSION_CRITICAL) != 0 ? $"{reason}, forced" : reason;
    }

    /// <summary>
    /// Gets a value indicating whether the session seems to be ending still: Windows says so, or the screen shows
    /// something else than the user's desktop ("This app is preventing shutdown", the lock screen).
    /// </summary>
    public static bool IsStillEnding =>
        PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_SHUTTINGDOWN) != 0 || !IsUserDesktopInFront();

    private static int SetLevel(uint level) =>
        PInvoke.SetProcessShutdownParameters(level, 0) ? 0 : Marshal.GetLastPInvokeError();

    private static unsafe bool IsUserDesktopInFront()
    {
        var desktop = PInvoke.OpenInputDesktop(default, false, DESKTOP_ACCESS_FLAGS.DESKTOP_READOBJECTS);
        if (desktop.IsNull)
        {
            return false; // Windows' own secure desktop can't be opened.
        }

        try
        {
            char* name = stackalloc char[64];
            return PInvoke.GetUserObjectInformation(new Windows.Win32.Foundation.HANDLE(desktop.Value), USER_OBJECT_INFORMATION_INDEX.UOI_NAME, name, 64 * sizeof(char), null)
                && new string(name).Equals("Default", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            PInvoke.CloseDesktop(desktop);
        }
    }
}

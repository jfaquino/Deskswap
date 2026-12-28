using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>
/// A message without content from a second instance of the app to the one that runs, through a hidden top-level window
/// found by its title.
/// </summary>
/// <param name="name">The message's name, the same in both instances.</param>
/// <param name="windowTitle">The title of the window that takes it.</param>
public sealed class InstanceMessage(string name, string windowTitle)
{
    private readonly uint _message = PInvoke.RegisterWindowMessage(name);

    /// <summary>
    /// Lets the window take the message from any program. Windows otherwise keeps messages of ordinary programs from one
    /// that runs as administrator, and a pinned button starts an ordinary one.
    /// </summary>
    /// <param name="window">The window that takes it.</param>
    /// <returns><see langword="false"/> if Windows refused.</returns>
    public bool Allow(nint window) =>
        _message != 0 && PInvoke.ChangeWindowMessageFilterEx((HWND)window, _message, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);

    /// <summary>Tells whether a message received is this one.</summary>
    /// <param name="message">The message number.</param>
    /// <returns><see langword="true"/> if it is.</returns>
    public bool Is(int message) => _message != 0 && (uint)message == _message;

    /// <summary>
    /// Sends the message to the running instance, and lets that one come to the front: the user's click started this one,
    /// so Windows would refuse the other.
    /// </summary>
    /// <returns><see langword="false"/> if no window takes it (yet).</returns>
    public unsafe bool Send()
    {
        var window = PInvoke.FindWindow(null, windowTitle);
        if (window.IsNull || _message == 0)
        {
            return false;
        }

        uint process;
        if (PInvoke.GetWindowThreadProcessId(window, &process) != 0)
        {
            PInvoke.AllowSetForegroundWindow(process); // Refused, the overview still opens.
        }

        return PInvoke.PostMessage(window, _message, default, default);
    }
}

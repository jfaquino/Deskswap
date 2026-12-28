using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// The window Windows tells that the session is ending (design §8.5). It is a hidden top-level window of its own:
/// the tray's dispatcher is a child of WinForms' message-only parking window, which never gets these messages, and
/// <c>SystemEvents</c> doesn't say when a session end is cancelled.
/// </summary>
internal sealed class SessionEndWindow : NativeWindow, IDisposable
{
    /// <summary>The window's title: never seen, but it lets a test find the window.</summary>
    private const string Title = "Deskswap session end";

    private readonly Action<string> _asked;
    private readonly Action<string> _ended;
    private readonly Action _cancelled;

    /// <summary>Creates the window on the current (UI) thread.</summary>
    /// <param name="asked">Windows asks whether the session may end. Runs before the answer, which is always yes.</param>
    /// <param name="ended">The session ends. The process may be terminated as soon as this returns.</param>
    /// <param name="cancelled">
    /// The session end was cancelled. Runs inside a message sent by another process, where outgoing COM calls fail:
    /// post anything that manages windows.
    /// </param>
    public SessionEndWindow(Action<string> asked, Action<string> ended, Action cancelled)
    {
        _asked = asked;
        _ended = ended;
        _cancelled = cancelled;
        CreateHandle(new CreateParams { Caption = Title });
    }

    public void Dispose() => DestroyHandle();

    protected override void WndProc(ref Message m)
    {
        switch (SessionEndSignals.Read(m.Msg, m.WParam))
        {
            case SessionEndSignal.Query:
                _asked(SessionEndSignals.DescribeReason(m.LParam));
                m.Result = 1;
                break;
            case SessionEndSignal.Ended:
                _ended(SessionEndSignals.DescribeReason(m.LParam));
                m.Result = 0;
                break;
            case SessionEndSignal.Cancelled:
                _cancelled();
                m.Result = 0;
                break;
            default:
                base.WndProc(ref m);
                break;
        }
    }
}

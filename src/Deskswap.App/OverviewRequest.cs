using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// The pinned overview button starts Deskswap with <see cref="Switch"/> (design §6.5). If a copy runs already, as when
/// the button's setting is off, the new one passes the click on to it and exits. This is the hidden window that takes it.
/// </summary>
internal sealed class OverviewRequest : NativeWindow, IDisposable
{
    /// <summary>The command-line switch: start if needed, and open the overview.</summary>
    public const string Switch = "--overview";

    private const string Title = "Deskswap overview request";

    /// <summary>How long to look for the other copy's window: it may be starting.</summary>
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    private static readonly InstanceMessage Click = new("Deskswap.Overview", Title);

    private readonly Action _asked;
    private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

    /// <summary>Creates the window on the current (UI) thread.</summary>
    /// <param name="asked">Another copy passed a click on.</param>
    public OverviewRequest(Action asked)
    {
        _asked = asked;
        CreateHandle(new CreateParams { Caption = Title });
        if (Elevation.IsElevated && !Click.Allow(Handle))
        {
            Log.Info("Overview button: running as administrator, Deskswap won't hear a pinned button.");
        }
    }

    /// <summary>Passes the click on to the copy that runs.</summary>
    public static void Send()
    {
        var until = DateTime.UtcNow + SendTimeout;
        while (!Click.Send())
        {
            if (DateTime.UtcNow > until)
            {
                Log.Info("Overview button: another Deskswap runs, but it doesn't take the click.");
                return;
            }

            Thread.Sleep(100);
        }
    }

    public void Dispose() => DestroyHandle();

    protected override void WndProc(ref Message m)
    {
        if (Click.Is(m.Msg))
        {
            _ui.Post(_ => _asked(), null);
            return;
        }

        base.WndProc(ref m);
    }
}

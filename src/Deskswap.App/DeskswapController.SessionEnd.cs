using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// The end of the Windows session (design §8.5): save the layout and show every hidden window when Windows asks, and
/// hide them again if it is cancelled. In between nothing is managed or saved, whether or not the user paused Deskswap.
/// </summary>
internal sealed partial class DeskswapController
{
    /// <summary>
    /// How long to wait for the layout to be on disk. Windows calls an app that takes 5 s to answer "not responding".
    /// </summary>
    private static readonly TimeSpan SessionEndSaveTimeout = TimeSpan.FromSeconds(2);

    private readonly SessionEnd _sessionEnd = new();

    /// <summary>Gets a value indicating whether windows are left alone: paused by the user, or the session is ending.</summary>
    private bool IsIdle => IsPaused || _sessionEnd.IsSuspended;

    /// <summary>Windows asks whether the session may end: saves the layout, then shows every window.</summary>
    /// <param name="reason">Why it ends, for the log.</param>
    public void OnSessionEndAsked(string reason)
    {
        if (_sessionEnd.Query(DateTime.UtcNow))
        {
            SaveAndShowForSessionEnd(reason);
        }
        else
        {
            Log.Info($"Session ending: asked again ({reason}); already saved and shown.");
        }
    }

    /// <summary>The session ends. Everything is written when this returns: the process may be terminated then.</summary>
    /// <param name="reason">Why it ends, for the log.</param>
    public void OnSessionEnded(string reason)
    {
        if (_sessionEnd.End())
        {
            SaveAndShowForSessionEnd(reason);
        }

        Log.Info($"Session ended ({reason}); exiting.");
        AppFiles.Writer.Flush(SessionEndSaveTimeout);
    }

    /// <summary>The session end was cancelled. Follow with a posted <see cref="ResumeAfterSessionEnd"/>.</summary>
    /// <returns><see langword="true"/> if there is something to resume.</returns>
    public bool OnSessionEndCancelled() => _sessionEnd.Cancel();

    /// <summary>Hides the windows of hidden desktops again after a cancelled session end, unless the user had paused Deskswap.</summary>
    public void ResumeAfterSessionEnd()
    {
        if (!_sessionEnd.TryResume())
        {
            return; // Windows asked again meanwhile.
        }

        if (IsPaused)
        {
            Log.Info("Session end cancelled; still paused.");
            return;
        }

        Log.Info("Session end cancelled; resumed.");
        Guard(() => Reconcile(ReconcileMode.Enforce));
        UpdatePictureTimer();
    }

    /// <summary>Resumes when Windows asked and then never said how it ended.</summary>
    private void ResumeIfSessionEndUnanswered()
    {
        if (_sessionEnd.CancelIfUnanswered(DateTime.UtcNow, () => SessionEndSignals.IsStillEnding))
        {
            Log.Info($"Windows didn't say how the session end went in {SessionEnd.AnswerTimeout.TotalSeconds:0} s; taking it as cancelled.");
            ResumeAfterSessionEnd();
        }
    }

    private void SaveAndShowForSessionEnd(string reason) => Guard(() =>
    {
        FinishSlides("the session ending");
        ScreenImage.ReleaseKeptMemory();
        CloseOverviewNow();
        WriteLayout();
        bool saved = AppFiles.Writer.Flush(SessionEndSaveTimeout);
        int shown = _applier.ShowAll();
        Log.Info($"Session ending: {(saved ? "saved the layout" : "the layout is still being written")}, showed {shown} hidden windows ({reason}).");
    });
}

using Deskswap.App.Resources;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>What the overview button on the taskbar does (design §6.5).</summary>
internal sealed partial class DeskswapController
{
    /// <summary>How long the message that Deskswap is paused stays on screen.</summary>
    private const int PausedNoticeMs = 4000;

    /// <summary>
    /// The last window in front that wasn't a taskbar, one of Windows' flyouts or the button's own: when the button is
    /// clicked, the window the user was in has already lost the keyboard to it.
    /// </summary>
    private nint _inFront;

    /// <summary>Gets the current monitors.</summary>
    public MonitorLayout Layout => _layout;

    /// <summary>Notes that a window came to the front. Window events leave out Deskswap's own, so those are told here.</summary>
    /// <param name="window">The window.</param>
    public void NoteInFront(nint window)
    {
        if (window != 0 && !WindowInspector.IsTaskbarOrFlyout(window))
        {
            _inFront = window;
        }
    }

    /// <summary>The overview button was clicked, or its pin while Deskswap runs without the button.</summary>
    public void ClickOverviewButton()
    {
        NoteOverviewPressForRestore();
        var action = OverviewButton.OnClick(IsPaused, _sessionEnd.IsSuspended, _displaysSettling);
        if (action == OverviewButtonAction.Toggle)
        {
            ToggleOverview(cameFrom: _inFront);
            return;
        }

        Log.Info($"Overview button: clicked, but there is no overview now ({action}).");
        GiveKeyboardTo(_inFront); // The click gave it to the button, which has nothing to do with it.
        if (action == OverviewButtonAction.SayPaused)
        {
            _indicators.ShowNotice(_layout.MonitorUnderCursor() ?? _layout.Primary, Strings.PausedTitle, Strings.PausedDetail, PausedNoticeMs);
        }
    }
}

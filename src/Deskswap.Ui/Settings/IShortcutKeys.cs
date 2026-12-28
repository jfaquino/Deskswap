using Deskswap.Core.Input;

namespace Deskswap.Ui.Settings;

/// <summary>What the Shortcuts page needs from the keyboard (m4-plan §2.4).</summary>
public interface IShortcutKeys
{
    /// <summary>
    /// Sends the chords pressed in a window to the page, and nowhere else, until <see cref="StopRecording"/>. The chord that
    /// pauses Deskswap still pauses it.
    /// </summary>
    /// <param name="window">The settings window's handle.</param>
    /// <param name="onChord">Called on the UI thread with each chord.</param>
    void Record(nint window, Action<KeyChord> onChord);

    /// <summary>Lets every shortcut run its command again. Does nothing if nothing is being recorded.</summary>
    void StopRecording();

    /// <summary>Tells whether Windows or an app registered a chord as a hotkey.</summary>
    /// <param name="chord">The chord.</param>
    /// <returns><see langword="true"/> if one did.</returns>
    bool IsRegistered(KeyChord chord);
}

using Deskswap.App.Resources;
using Deskswap.Core.Input;
using Deskswap.Platform;
using Deskswap.Ui.Settings;

namespace Deskswap.App;

/// <summary>Connects the Shortcuts page to the keyboard hook, and gives it its words.</summary>
/// <param name="hook">The keyboard hook.</param>
/// <param name="dispatcher">Runs work on the UI thread.</param>
internal sealed class ShortcutKeys(KeyboardHook hook, Control dispatcher) : IShortcutKeys
{
    /// <summary>The first and last virtual-key codes whose character depends on the keyboard's layout.</summary>
    private const int FirstLayoutKey = 0xBA;
    private const int LastLayoutKey = 0xE2;

    private const int NumPad0 = 0x60;

    private Action<KeyChord>? _onChord;

    /// <summary>Makes the page's text.</summary>
    public static ShortcutsText CreateText() => new()
    {
        Hint = Strings.Shortcut("Hint"),
        SwitchGroup = Strings.Shortcut("SwitchGroup"),
        MoveGroup = Strings.Shortcut("MoveGroup"),
        DesktopsGroup = Strings.Shortcut("DesktopsGroup"),
        OverviewGroup = Strings.Shortcut("OverviewGroup"),
        SafetyGroup = Strings.Shortcut("SafetyGroup"),
        Command = action => Strings.Shortcut(action.Command.ToString(), action.Argument),
        Key = key => KeyText(key, spoken: false),
        SpokenKey = key => KeyText(key, spoken: true),
        Modifier = modifier => Strings.Shortcut($"Key{modifier}"),
        NoShortcut = Strings.Shortcut("None"),
        AddTo = name => Strings.Shortcut("AddTo", name),
        Change = (chord, name) => Strings.Shortcut("Change", chord, name),
        Remove = (chord, name) => Strings.Shortcut("Remove", chord, name),
        Reset = name => Strings.Shortcut("Reset", name),
        ResetAll = Strings.Shortcut("ResetAll"),
        UndoResetAll = Strings.Shortcut("UndoResetAll"),
        PressKeys = Strings.Shortcut("PressKeys"),
        ReplacesWindows = Strings.Shortcut("ReplacesWindows"),
        UsedByAnotherApp = Strings.Shortcut("UsedByAnotherApp"),
        DoesNotWork = Strings.Shortcut("DoesNotWork"),
        NeedsModifier = Strings.Shortcut("NeedsModifier"),
        KeptByWindows = chord => Strings.Shortcut("KeptByWindows", chord),
        AlreadyHere = chord => Strings.Shortcut("AlreadyHere", chord),
        UsedByCommand = (chord, name) => Strings.Shortcut("UsedByCommand", chord, name),
        PauseNeedsOne = Strings.Shortcut("PauseNeedsOne"),
        Saved = chord => Strings.Shortcut("Saved", chord),
        Removed = chord => Strings.Shortcut("Removed", chord),
        WasReset = Strings.Shortcut("WasReset"),
        HelpSection = Strings.Shortcut("HelpSection"),
        Touchpad = Strings.Shortcut("Touchpad"),
        TouchpadDetail = Strings.Shortcut("TouchpadDetail"),
        OtherTools = Strings.Shortcut("OtherTools"),
        OtherToolsDetail = Strings.Shortcut("OtherToolsDetail"),
        Reserved = Strings.Shortcut("Reserved"),
        ReservedDetail = Strings.Shortcut("ReservedDetail"),
    };

    /// <inheritdoc/>
    public void Record(nint window, Action<KeyChord> onChord)
    {
        _onChord = onChord;

        // One pressed right before the recording ended is dropped: by then it may be another's turn.
        hook.Record(window, chord => dispatcher.BeginInvoke(() =>
        {
            if (_onChord == onChord)
            {
                onChord(chord);
            }
        }));
    }

    /// <inheritdoc/>
    public void StopRecording()
    {
        _onChord = null;
        hook.StopRecording();
    }

    /// <inheritdoc/>
    public bool IsRegistered(KeyChord chord) => HotkeyProbe.IsRegistered(chord);

    /// <summary>Writes a key in the user's language, and as their keyboard has it where that depends on the layout.</summary>
    private static string KeyText(int key, bool spoken)
    {
        string name = ShortcutText.KeyName(key);
        return (spoken ? Strings.FindShortcut($"SpokenKey{name}") : null)
            ?? (key is >= FirstLayoutKey and <= LastLayoutKey ? KeyLabels.CharacterOf(key) : null)
            ?? Strings.FindShortcut($"Key{name}")
            ?? (key is >= NumPad0 and <= NumPad0 + 9 ? $"Num {key - NumPad0}" : name);
    }
}

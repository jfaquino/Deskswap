using Deskswap.Core.Input;

namespace Deskswap.Ui.Settings;

/// <summary>Localized text of the Shortcuts page; the app fills it in (design §11).</summary>
public sealed record ShortcutsText
{
    /// <summary>Gets what to do on the page.</summary>
    public required string Hint { get; init; }

    /// <summary>Gets the heading of the commands that switch desktops.</summary>
    public required string SwitchGroup { get; init; }

    /// <summary>Gets the heading of the commands that move a window.</summary>
    public required string MoveGroup { get; init; }

    /// <summary>Gets the heading of the commands that add and remove desktops.</summary>
    public required string DesktopsGroup { get; init; }

    /// <summary>Gets the heading of the overview's commands.</summary>
    public required string OverviewGroup { get; init; }

    /// <summary>Gets the heading of the command that pauses Deskswap.</summary>
    public required string SafetyGroup { get; init; }

    /// <summary>Gets the function that names a command.</summary>
    public required Func<ShortcutAction, string> Command { get; init; }

    /// <summary>Gets the function that writes a key as it is on the keyboard ("←").</summary>
    public required Func<int, string> Key { get; init; }

    /// <summary>Gets the function that writes a key for screen readers ("Left arrow").</summary>
    public required Func<int, string> SpokenKey { get; init; }

    /// <summary>Gets the function that writes one modifier.</summary>
    public required Func<KeyModifiers, string> Modifier { get; init; }

    /// <summary>Gets what stands in place of the chords of a command without any.</summary>
    public required string NoShortcut { get; init; }

    /// <summary>Gets the function that names the button that adds a chord to a command.</summary>
    public required Func<string, string> AddTo { get; init; }

    /// <summary>Gets the function that names the button that records another chord in place of one (first) of a command (second).</summary>
    public required Func<string, string, string> Change { get; init; }

    /// <summary>Gets the function that names the button that removes a chord (first) from a command (second).</summary>
    public required Func<string, string, string> Remove { get; init; }

    /// <summary>Gets the function that names the button that gives a command its default chords back.</summary>
    public required Func<string, string> Reset { get; init; }

    /// <summary>Gets the button that gives every command its default chords back.</summary>
    public required string ResetAll { get; init; }

    /// <summary>Gets the button that undoes it.</summary>
    public required string UndoResetAll { get; init; }

    /// <summary>Gets what the recorder asks for.</summary>
    public required string PressKeys { get; init; }

    /// <summary>Gets the status of a chord that replaces one of Windows'.</summary>
    public required string ReplacesWindows { get; init; }

    /// <summary>Gets the status of a chord another app registered.</summary>
    public required string UsedByAnotherApp { get; init; }

    /// <summary>Gets the status of a chord that never runs its command.</summary>
    public required string DoesNotWork { get; init; }

    /// <summary>Gets why a key alone can't be a shortcut.</summary>
    public required string NeedsModifier { get; init; }

    /// <summary>Gets the function that says Windows keeps a chord.</summary>
    public required Func<string, string> KeptByWindows { get; init; }

    /// <summary>Gets the function that says the command already has a chord.</summary>
    public required Func<string, string> AlreadyHere { get; init; }

    /// <summary>Gets the function that says a chord (first) belongs to another command (second).</summary>
    public required Func<string, string, string> UsedByCommand { get; init; }

    /// <summary>Gets why the last chord that pauses Deskswap can't be removed.</summary>
    public required string PauseNeedsOne { get; init; }

    /// <summary>Gets the function that says, for screen readers, that a command has a new chord.</summary>
    public required Func<string, string> Saved { get; init; }

    /// <summary>Gets the function that says, for screen readers, that a chord was removed.</summary>
    public required Func<string, string> Removed { get; init; }

    /// <summary>Gets what is said, for screen readers, after going back to the defaults.</summary>
    public required string WasReset { get; init; }

    /// <summary>Gets the heading of the help at the end.</summary>
    public required string HelpSection { get; init; }

    /// <summary>Gets the title of the help on touchpad gestures.</summary>
    public required string Touchpad { get; init; }

    /// <summary>Gets how to use touchpad gestures.</summary>
    public required string TouchpadDetail { get; init; }

    /// <summary>Gets the title of the help on other keyboard tools.</summary>
    public required string OtherTools { get; init; }

    /// <summary>Gets what other keyboard tools can do to a shortcut.</summary>
    public required string OtherToolsDetail { get; init; }

    /// <summary>Gets the title of the help on the chords Windows keeps.</summary>
    public required string Reserved { get; init; }

    /// <summary>Gets which chords Windows keeps.</summary>
    public required string ReservedDetail { get; init; }

    /// <summary>Writes a chord as text.</summary>
    /// <param name="chord">The chord.</param>
    /// <param name="spoken">Whether it is for screen readers.</param>
    /// <returns>The text ("Win+Ctrl+←").</returns>
    public string Write(KeyChord chord, bool spoken = false) =>
        string.Join('+', Modifiers(chord.Modifiers).Append(spoken ? SpokenKey(chord.VirtualKey) : Key(chord.VirtualKey)));

    /// <summary>Writes each modifier of a set, in the order chords are written.</summary>
    /// <param name="modifiers">The modifiers.</param>
    /// <returns>Their names.</returns>
    public IEnumerable<string> Modifiers(KeyModifiers modifiers) =>
        new[] { KeyModifiers.Win, KeyModifiers.Ctrl, KeyModifiers.Shift, KeyModifiers.Alt }
            .Where(modifier => modifiers.HasFlag(modifier))
            .Select(Modifier);
}

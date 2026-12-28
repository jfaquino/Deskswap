namespace Deskswap.Core.Input;

/// <summary>
/// Windows 11's own shortcuts (m4-plan §2.4). Windows can say that a chord is registered but not by whom, so this list
/// tells its own from other apps'. A chord missing here is only described wrongly, as another app's.
/// </summary>
/// <remarks>
/// Microsoft's published list, plus the <c>Win</c> chords found registered on Windows 11 build 26300 that no app running
/// there has in its settings.
/// </remarks>
public static class WindowsShortcuts
{
    private const KeyModifiers Win = KeyModifiers.Win;
    private const KeyModifiers Ctrl = KeyModifiers.Ctrl;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers Alt = KeyModifiers.Alt;

    private static readonly HashSet<KeyChord> Kept = [.. Chords(Win, "L"), .. Chords(Ctrl | Alt, "Delete")];

    private static readonly HashSet<KeyChord> Used =
    [
        .. Kept,
        .. Chords(Win, "A B C D E F G H I J K M N O P Q R S T U V W X Y Z 0 1 2 3 4 5 6 7 8 9"),
        .. Chords(Win, "Left Right Up Down Home Tab Space Enter Esc Pause PrintScreen Backspace F1 F11"),
        .. Chords(Win, "Plus Minus NumPlus NumMinus Comma Period Semicolon Slash"),
        .. Chords(Win | Shift, "A C M P R S T V W Left Right Up Down Space Enter Tab 0 1 2 3 4 5 6 7 8 9"),
        .. Chords(Win | Ctrl, "C D E F H L M N O P Q S V Left Right F4 Enter Space Tab Backspace OpenBracket CloseBracket 0 1 2 3 4 5 6 7 8 9"),
        .. Chords(Win | Alt, "B D F G H K M R T W Y PrintScreen Enter Tab Left Right Up Down 0 1 2 3 4 5 6 7 8 9"),
        .. Chords(Win | Ctrl | Shift, "B L X Space 0 1 2 3 4 5 6 7 8 9"),
        .. Chords(Win | Ctrl | Shift | Alt, "D L N O P T W X Y Space"), // The Office key.
        .. Chords(Alt, "Tab Esc F4 Space"),
        .. Chords(Alt | Shift, "Tab Esc"),
        .. Chords(Ctrl, "Esc"),
        .. Chords(Ctrl | Shift, "Esc"),
        .. Chords(Ctrl | Alt, "Tab"),
    ];

    /// <summary>
    /// Tells whether Windows acts on a chord whatever a keyboard hook does: <c>Win+L</c> locks the PC, and
    /// <c>Ctrl+Alt+Del</c> never reaches one.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns><see langword="true"/> if no app can have it.</returns>
    public static bool IsKeptByWindows(KeyChord chord) => Kept.Contains(chord);

    /// <summary>Tells whether a chord does something in Windows itself.</summary>
    /// <param name="chord">The chord.</param>
    /// <returns><see langword="true"/> if it does.</returns>
    public static bool IsUsedByWindows(KeyChord chord) => Used.Contains(chord);

    private static IEnumerable<KeyChord> Chords(KeyModifiers modifiers, string keys) =>
        keys.Split(' ').Select(key => new KeyChord(modifiers, ShortcutText.KeyCode(key)));
}

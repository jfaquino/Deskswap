using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Deskswap.Core.Input;

/// <summary>
/// The text form of a key chord in <c>settings.json</c> (m4-plan §2.3): the modifiers in the order
/// <c>Win</c>, <c>Ctrl</c>, <c>Shift</c>, <c>Alt</c>, then the key, joined by <c>+</c>, as in <c>Win+Ctrl+Left</c>.
/// Parsing ignores case and spaces and accepts a few aliases (<c>Control</c>, <c>Windows</c>, <c>Escape</c>); printing
/// always gives the canonical form. A key without a name is written as its virtual-key code, <c>0xBA</c>.
/// </summary>
public static class ShortcutText
{
    private static readonly (KeyModifiers Modifier, string Name)[] ModifierNames =
    [
        (KeyModifiers.Win, "Win"),
        (KeyModifiers.Ctrl, "Ctrl"),
        (KeyModifiers.Shift, "Shift"),
        (KeyModifiers.Alt, "Alt"),
    ];

    private static readonly Dictionary<string, KeyModifiers> ModifierAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Win"] = KeyModifiers.Win,
        ["Windows"] = KeyModifiers.Win,
        ["Ctrl"] = KeyModifiers.Ctrl,
        ["Control"] = KeyModifiers.Ctrl,
        ["Shift"] = KeyModifiers.Shift,
        ["Alt"] = KeyModifiers.Alt,
    };

    private static readonly Dictionary<int, string> KeyNames = CreateKeyNames();

    private static readonly Dictionary<string, int> KeysByName = CreateKeysByName();

    /// <summary>Gets the text form of a chord.</summary>
    /// <param name="chord">The chord.</param>
    /// <returns>The canonical text, for example <c>Win+Ctrl+Shift+3</c>.</returns>
    public static string Format(KeyChord chord)
    {
        var text = new StringBuilder();
        foreach (var (modifier, name) in ModifierNames)
        {
            if (chord.Modifiers.HasFlag(modifier))
            {
                text.Append(name).Append('+');
            }
        }

        return text.Append(KeyName(chord.VirtualKey)).ToString();
    }

    /// <summary>Gets the name of a key as <see cref="Format"/> writes it.</summary>
    /// <param name="virtualKey">The virtual-key code.</param>
    /// <returns>The name, or the code in hexadecimal (<c>0xBA</c>) for a key without one.</returns>
    public static string KeyName(int virtualKey) =>
        KeyNames.TryGetValue(virtualKey, out string? name)
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"0x{virtualKey:X2}");

    /// <summary>Gets the virtual-key code of a key by the name <see cref="Format"/> writes.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The code.</returns>
    internal static int KeyCode(string name) => KeysByName[name];

    /// <summary>
    /// Reads a chord. It must have at least one modifier and exactly one main key that is not itself a modifier, as
    /// every bindable shortcut does (<see cref="ShortcutMap"/>).
    /// </summary>
    /// <param name="text">The text, for example <c>Win+Ctrl+Left</c>.</param>
    /// <param name="chord">The chord, when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> if the text is a valid chord.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var modifiers = KeyModifiers.None;
        int? key = null;
        foreach (string rawPart in text.Split('+'))
        {
            string part = rawPart.Trim();
            if (ModifierAliases.TryGetValue(part, out var modifier))
            {
                if (key is not null || modifiers.HasFlag(modifier))
                {
                    return false; // Modifiers come first, each once.
                }

                modifiers |= modifier;
            }
            else if (key is null && TryParseKey(part, out int virtualKey))
            {
                key = virtualKey;
            }
            else
            {
                return false;
            }
        }

        if (key is not int mainKey || modifiers == KeyModifiers.None || VirtualKeys.ModifierOf(mainKey) != KeyModifiers.None)
        {
            return false;
        }

        chord = new KeyChord(modifiers, mainKey);
        return true;
    }

    private static bool TryParseKey(string part, out int virtualKey)
    {
        if (KeysByName.TryGetValue(part, out virtualKey))
        {
            return true;
        }

        return part.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(part.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out virtualKey)
            && virtualKey is > 0 and < 0xFF;
    }

    private static Dictionary<int, string> CreateKeyNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x08] = "Backspace",
            [VirtualKeys.Tab] = "Tab",
            [0x0D] = "Enter",
            [0x13] = "Pause",
            [VirtualKeys.Escape] = "Esc",
            [0x20] = "Space",
            [0x21] = "PageUp",
            [0x22] = "PageDown",
            [0x23] = "End",
            [0x24] = "Home",
            [VirtualKeys.Left] = "Left",
            [VirtualKeys.Up] = "Up",
            [VirtualKeys.Right] = "Right",
            [VirtualKeys.Down] = "Down",
            [0x2C] = "PrintScreen",
            [0x2D] = "Insert",
            [0x2E] = "Delete",
            [0x6A] = "NumMultiply",
            [0x6B] = "NumPlus",
            [0x6D] = "NumMinus",
            [0x6E] = "NumDecimal",
            [0x6F] = "NumDivide",
            [0xBA] = "Semicolon",
            [0xBB] = "Plus",
            [0xBC] = "Comma",
            [0xBD] = "Minus",
            [0xBE] = "Period",
            [0xBF] = "Slash",
            [0xC0] = "Backquote",
            [0xDB] = "OpenBracket",
            [0xDC] = "Backslash",
            [0xDD] = "CloseBracket",
            [0xDE] = "Quote",
        };

        for (int digit = 0; digit <= 9; digit++)
        {
            names[VirtualKeys.Digit(digit)] = digit.ToString(CultureInfo.InvariantCulture);
            names[0x60 + digit] = string.Create(CultureInfo.InvariantCulture, $"Num{digit}");
        }

        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            names[letter] = letter.ToString();
        }

        for (int f = 1; f <= 24; f++)
        {
            names[0x70 + f - 1] = string.Create(CultureInfo.InvariantCulture, $"F{f}");
        }

        return names;
    }

    private static Dictionary<string, int> CreateKeysByName()
    {
        var keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (virtualKey, name) in KeyNames)
        {
            keys[name] = virtualKey;
        }

        keys["Escape"] = VirtualKeys.Escape;
        keys["Return"] = 0x0D;
        keys["Del"] = 0x2E;
        keys["Ins"] = 0x2D;
        keys["PgUp"] = 0x21;
        keys["PgDn"] = 0x22;
        return keys;
    }
}

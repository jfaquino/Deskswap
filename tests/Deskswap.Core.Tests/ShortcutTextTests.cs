using Deskswap.Core.Input;

namespace Deskswap.Core.Tests;

/// <summary>m4-plan §2.3: the text form of shortcuts in <c>settings.json</c>.</summary>
public class ShortcutTextTests
{
    private const KeyModifiers WinCtrl = KeyModifiers.Win | KeyModifiers.Ctrl;

    [Theory]
    [InlineData("Win+Ctrl+Left", WinCtrl, VirtualKeys.Left)]
    [InlineData("Win+Tab", KeyModifiers.Win, VirtualKeys.Tab)]
    [InlineData("Win+Ctrl+Shift+3", WinCtrl | KeyModifiers.Shift, 0x33)]
    [InlineData("Win+Ctrl+Shift+F12", WinCtrl | KeyModifiers.Shift, VirtualKeys.F12)]
    [InlineData("Ctrl+Alt+Num7", KeyModifiers.Ctrl | KeyModifiers.Alt, 0x67)]
    [InlineData("Win+Ctrl+D", WinCtrl, VirtualKeys.D)]
    public void Canonical_text_parses_and_prints_back(string text, KeyModifiers modifiers, int key)
    {
        Assert.True(ShortcutText.TryParse(text, out var chord));
        Assert.Equal(new KeyChord(modifiers, key), chord);
        Assert.Equal(text, ShortcutText.Format(chord));
    }

    [Theory]
    [InlineData("ctrl+win+left")]
    [InlineData(" Win + Ctrl + Left ")]
    [InlineData("Windows+Control+LEFT")]
    [InlineData("Win+Ctrl+0x25")]
    public void Case_spaces_order_aliases_and_codes_are_accepted(string text)
    {
        Assert.True(ShortcutText.TryParse(text, out var chord));
        Assert.Equal("Win+Ctrl+Left", ShortcutText.Format(chord));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Left")] // No modifier.
    [InlineData("Win+Ctrl")] // No main key.
    [InlineData("Win+Shift")] // Modifier as the main key.
    [InlineData("Win+0x10")] // Shift by its code.
    [InlineData("Win+Ctrl+Left+Right")] // Two main keys.
    [InlineData("Win+Left+Ctrl")] // Modifier after the key.
    [InlineData("Win+Win+Left")]
    [InlineData("Win+Ctrl+Banana")]
    [InlineData("Win++Left")]
    [InlineData("Win+0x100")]
    [InlineData("Win+0xZZ")]
    public void Invalid_text_is_rejected(string text)
    {
        Assert.False(ShortcutText.TryParse(text, out _));
    }

    [Fact]
    public void Null_is_rejected()
    {
        Assert.False(ShortcutText.TryParse(null, out _));
    }

    [Fact]
    public void Every_non_modifier_key_round_trips_with_every_modifier_set()
    {
        for (int key = 1; key < 0xFF; key++)
        {
            if (VirtualKeys.ModifierOf(key) != KeyModifiers.None)
            {
                continue;
            }

            for (int modifiers = 1; modifiers <= 15; modifiers++)
            {
                var chord = new KeyChord((KeyModifiers)modifiers, key);
                string text = ShortcutText.Format(chord);

                Assert.True(ShortcutText.TryParse(text, out var parsed), text);
                Assert.Equal(chord, parsed);
            }
        }
    }

    [Fact]
    public void Every_default_shortcut_round_trips()
    {
        foreach (var chord in ShortcutMap.Defaults.Bindings.Keys)
        {
            Assert.True(ShortcutText.TryParse(ShortcutText.Format(chord), out var parsed));
            Assert.Equal(chord, parsed);
        }
    }

    [Fact]
    public void A_key_without_a_name_is_written_as_its_code()
    {
        Assert.Equal("Win+0xE8", ShortcutText.Format(new KeyChord(KeyModifiers.Win, 0xE8)));
    }
}

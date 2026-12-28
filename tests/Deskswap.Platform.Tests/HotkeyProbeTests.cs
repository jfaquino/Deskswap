using Deskswap.Core.Input;

namespace Deskswap.Platform.Tests;

/// <summary>m4-plan §2.4: finding out whether a chord is registered as a hotkey.</summary>
public class HotkeyProbeTests
{
    [Fact]
    public void Asking_leaves_a_free_chord_free()
    {
        // Every modifier and F23: nobody has it.
        var chord = new KeyChord(KeyModifiers.Win | KeyModifiers.Ctrl | KeyModifiers.Shift | KeyModifiers.Alt, 0x86);

        Assert.False(HotkeyProbe.IsRegistered(chord));
        Assert.False(HotkeyProbe.IsRegistered(chord));
    }
}

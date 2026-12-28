using System.Text.Json.Nodes;
using Deskswap.Core.Input;

namespace Deskswap.Core.Tests;

/// <summary>Design §6.1 and m4-plan §2.4: what the shortcut editor allows, refuses and reports.</summary>
public class ShortcutEditorTests
{
    private static readonly ShortcutAction Next = new(ShortcutCommand.NextDesktop);
    private static readonly ShortcutAction Previous = new(ShortcutCommand.PreviousDesktop);
    private static readonly ShortcutAction Overview = new(ShortcutCommand.ToggleOverview);
    private static readonly ShortcutAction Pause = new(ShortcutCommand.TogglePause);

    private static ShortcutBindings Defaults => ShortcutBindings.Defaults;

    [Theory]
    [InlineData("Win+L", ShortcutRefusal.KeptByWindows)]
    [InlineData("Ctrl+Alt+Delete", ShortcutRefusal.KeptByWindows)]
    [InlineData("Shift+F5", ShortcutRefusal.WouldBreakTyping)]
    [InlineData("Win+Ctrl+Left", ShortcutRefusal.UsedByCommand)]
    [InlineData("Win+Ctrl+Right", ShortcutRefusal.AlreadyHere)]
    [InlineData("Win+Alt+Right", ShortcutRefusal.None)]
    [InlineData("Ctrl+Alt+K", ShortcutRefusal.None)]
    [InlineData("Win+Shift+L", ShortcutRefusal.None)]
    [InlineData("Win+Ctrl+Alt+Delete", ShortcutRefusal.None)]
    public void A_chord_is_checked_for_a_command(string chord, ShortcutRefusal expected)
    {
        Assert.Equal(expected, ShortcutEditor.Check(Defaults, Next, Chord(chord), out var usedBy));
        Assert.Equal(expected == ShortcutRefusal.UsedByCommand ? Previous : default, usedBy);
    }

    [Fact]
    public void A_key_alone_or_a_modifier_as_the_main_key_is_refused()
    {
        Assert.Equal(ShortcutRefusal.WouldBreakTyping, ShortcutEditor.Check(Defaults, Next, new KeyChord(KeyModifiers.None, 0x4B), out _));
        Assert.Equal(ShortcutRefusal.NoMainKey, ShortcutEditor.Check(Defaults, Next, new KeyChord(KeyModifiers.Win, VirtualKeys.LeftControl), out _));
    }

    [Fact]
    public void Put_adds_a_chord_at_the_end_or_takes_the_place_of_one()
    {
        var added = ShortcutEditor.Put(Defaults, Overview, Chord("Ctrl+Alt+K"));
        var replaced = ShortcutEditor.Put(added, Overview, Chord("Ctrl+Alt+J"), replacing: Chord("Win+Tab"));

        Assert.Equal(["Win+Tab", "Win+Ctrl+Up", "Ctrl+Alt+K"], Keys(added, Overview));
        Assert.Equal(["Ctrl+Alt+J", "Win+Ctrl+Up", "Ctrl+Alt+K"], Keys(replaced, Overview));
        Assert.Equal(Overview, replaced.ToMap().Bindings[Chord("Ctrl+Alt+J")]);
        Assert.False(replaced.ToMap().Bindings.ContainsKey(Chord("Win+Tab")));
    }

    [Fact]
    public void Put_throws_for_a_refused_chord()
    {
        Assert.Throws<ArgumentException>(() => ShortcutEditor.Put(Defaults, Next, Chord("Win+L")));
        Assert.Throws<ArgumentException>(() => ShortcutEditor.Put(Defaults, Next, Chord("Win+Ctrl+Left")));
    }

    [Fact]
    public void A_command_can_lose_all_its_chords_except_the_one_that_pauses()
    {
        var unbound = ShortcutEditor.Remove(Defaults, Next, Chord("Win+Ctrl+Right"));

        Assert.Empty(Keys(unbound, Next));
        Assert.False(ShortcutEditor.CanRemove(Defaults, Pause, Chord("Win+Ctrl+Shift+F12")));
        Assert.Throws<InvalidOperationException>(() => ShortcutEditor.Remove(Defaults, Pause, Chord("Win+Ctrl+Shift+F12")));
    }

    [Fact]
    public void A_pause_chord_can_go_once_there_is_another_that_works()
    {
        var two = ShortcutEditor.Put(Defaults, Pause, Chord("Ctrl+Alt+P"));

        Assert.Equal(["Ctrl+Alt+P"], Keys(ShortcutEditor.Remove(two, Pause, Chord("Win+Ctrl+Shift+F12")), Pause));

        // One that Windows keeps, from a file edited by hand, doesn't count.
        var useless = With(Defaults, Pause, "Win+L", "Win+Ctrl+Shift+F12");
        Assert.False(ShortcutEditor.CanRemove(useless, Pause, Chord("Win+Ctrl+Shift+F12")));
        Assert.True(ShortcutEditor.CanRemove(useless, Pause, Chord("Win+L")));
    }

    [Fact]
    public void Reset_gives_a_command_its_default_chords_back()
    {
        var changed = With(Defaults, Overview, "Ctrl+Alt+K");

        Assert.False(ShortcutEditor.IsDefault(changed, Overview));
        Assert.Null(ShortcutEditor.BlocksReset(changed, Overview));
        Assert.Equal(Defaults, ShortcutEditor.Reset(changed, Overview));
    }

    [Fact]
    public void Reset_is_blocked_while_another_command_has_a_default_chord()
    {
        var changed = With(With(Defaults, Overview, "Ctrl+Alt+K"), Next, "Win+Tab");

        Assert.Equal((Next, Chord("Win+Tab")), ShortcutEditor.BlocksReset(changed, Overview));
        Assert.Throws<InvalidOperationException>(() => ShortcutEditor.Reset(changed, Overview));
    }

    [Fact]
    public void Reset_all_restores_the_defaults_and_unbinds_commands_without_any()
    {
        var twelve = new ShortcutAction(ShortcutCommand.GoToDesktop, 12);
        var changed = ShortcutEditor.Put(With(Defaults, Next, "Win+Alt+Right"), twelve, Chord("Ctrl+Alt+F2"));

        var reset = ShortcutEditor.ResetAll(changed);

        Assert.All(Defaults.All, binding => Assert.Equal(binding, reset.Find(binding.Action)));
        Assert.Empty(Keys(reset, twelve)); // Kept, empty, so that the file's entry is rewritten.
    }

    [Theory]
    [InlineData("Win+Ctrl+Right", true, ShortcutStatus.ReplacesWindows)]
    [InlineData("Win+Ctrl+Right", false, ShortcutStatus.ReplacesWindows)]
    [InlineData("Ctrl+Alt+K", true, ShortcutStatus.UsedByAnotherApp)]
    [InlineData("Ctrl+Alt+K", false, ShortcutStatus.Free)]
    [InlineData("Win+L", false, ShortcutStatus.DoesNotWork)]
    public void A_chord_has_a_status(string chord, bool isRegistered, ShortcutStatus expected)
    {
        var bindings = With(Defaults, Next, chord);

        Assert.Equal(expected, ShortcutEditor.StatusOf(bindings, Next, Chord(chord), isRegistered));
    }

    [Fact]
    public void A_chord_two_commands_have_works_only_for_the_first()
    {
        var bindings = With(Defaults, Overview, "Win+Ctrl+Left");

        Assert.Equal(ShortcutStatus.ReplacesWindows, ShortcutEditor.StatusOf(bindings, Previous, Chord("Win+Ctrl+Left"), false));
        Assert.Equal(ShortcutStatus.DoesNotWork, ShortcutEditor.StatusOf(bindings, Overview, Chord("Win+Ctrl+Left"), false));
    }

    [Theory]
    [InlineData("Win+Tab")]
    [InlineData("Win+Ctrl+D")]
    [InlineData("Win+Ctrl+F4")]
    [InlineData("Win+Ctrl+Shift+3")]
    [InlineData("Alt+Tab")]
    [InlineData("Win+L")]
    public void Windows_own_shortcuts_are_known(string chord) => Assert.True(WindowsShortcuts.IsUsedByWindows(Chord(chord)));

    [Fact]
    public void A_working_pause_chord_is_left_alone()
    {
        var bindings = With(Defaults, Pause, "Ctrl+Alt+P");

        Assert.Same(bindings, ShortcutEditor.KeepPause(bindings, out var added));
        Assert.Null(added);
    }

    [Theory]
    [InlineData]
    [InlineData("Win+L")]
    [InlineData("Win+Ctrl+Left")] // "Previous desktop" has it and comes first.
    public void Without_a_working_pause_chord_the_default_comes_back(params string[] keys)
    {
        var kept = ShortcutEditor.KeepPause(With(Defaults, Pause, keys), out var added);

        Assert.Equal(Chord("Win+Ctrl+Shift+F12"), added);
        Assert.Equal(Defaults, kept);
    }

    [Fact]
    public void If_the_default_pause_chord_is_taken_the_next_free_one_is_used()
    {
        var bindings = With(With(With(Defaults, Pause), Next, "Win+Ctrl+Shift+F12"), Previous, "Win+Ctrl+Shift+F11");

        var kept = ShortcutEditor.KeepPause(bindings, out var added);

        Assert.Equal(Chord("Win+Ctrl+Shift+F10"), added);
        Assert.Equal(Pause, kept.ToMap().Bindings[Chord("Win+Ctrl+Shift+F10")]);
        Assert.Equal(["Win+Ctrl+Shift+F12"], Keys(kept, Next));
        Assert.Equal(["Win+Ctrl+Shift+F11"], Keys(kept, Previous));
    }

    [Fact]
    public void If_every_pause_chord_is_taken_the_default_is_taken_back()
    {
        var bindings = With(With(Defaults, Pause), Next, [.. Enumerable.Range(1, 12).Select(f => $"Win+Ctrl+Shift+F{f}")]);

        var kept = ShortcutEditor.KeepPause(bindings, out _);

        Assert.Equal(Pause, kept.ToMap().Bindings[Chord("Win+Ctrl+Shift+F12")]);
        Assert.Equal(11, Keys(kept, Next).Length);
    }

    [Fact]
    public void A_file_without_a_pause_chord_gets_one_and_it_is_saved()
    {
        var read = Read("""{ "shortcuts": [ { "command": "togglePause", "keys": [] } ] }""");

        Assert.Equal(Chord("Win+Ctrl+Shift+F12"), read.PauseShortcutAdded);
        Assert.Contains(read.Problems, problem => problem.Contains("Win+Ctrl+Shift+F12", StringComparison.Ordinal));
        var again = SettingsJson.Read(SettingsJson.Write(read.Settings, read));
        Assert.Null(again.PauseShortcutAdded);
        Assert.Equal(Defaults, again.Settings.Shortcuts);
    }

    [Fact]
    public void A_file_whose_default_pause_chord_is_taken_gets_another_and_keeps_the_rest()
    {
        var read = Read("""
            { "shortcuts": [
              { "command": "togglePause", "keys": ["nonsense"] },
              { "command": "nextDesktop", "keys": ["Win+Ctrl+Shift+F12"] } ] }
            """);

        var again = SettingsJson.Read(SettingsJson.Write(read.Settings, read));

        Assert.Equal(Chord("Win+Ctrl+Shift+F11"), read.PauseShortcutAdded);
        Assert.Equal(["Win+Ctrl+Shift+F11"], Keys(again.Settings.Shortcuts, Pause));
        Assert.Equal(["Win+Ctrl+Shift+F12"], Keys(again.Settings.Shortcuts, Next));
        Assert.Null(again.PauseShortcutAdded);
    }

    [Fact]
    public void A_changed_shortcut_survives_a_restart()
    {
        var basis = SettingsJson.Read(null);
        var changed = ShortcutEditor.Put(Defaults, Next, Chord("Win+Alt+Right"), replacing: Chord("Win+Ctrl+Right"));

        var read = Read(SettingsJson.Serialize(SettingsJson.Write(basis.Settings with { Shortcuts = changed }, basis)));

        Assert.Equal(["Win+Alt+Right"], Keys(read.Settings.Shortcuts, Next));
    }

    [Fact]
    public void The_paused_and_overview_maps_follow_the_users_shortcuts()
    {
        var map = With(With(Defaults, Pause, "Ctrl+Alt+P"), Next, "Win+Alt+Right").ToMap();

        Assert.Equal(new Dictionary<KeyChord, ShortcutAction> { [Chord("Ctrl+Alt+P")] = Pause }, map.Only(ShortcutCommand.TogglePause).Bindings);
        Assert.Equal(Next, map.WhileOverviewOpen().Bindings[Chord("Win+Alt+Right")]);
    }

    private static KeyChord Chord(string text)
    {
        Assert.True(ShortcutText.TryParse(text, out var chord));
        return chord;
    }

    private static string[] Keys(ShortcutBindings bindings, ShortcutAction action) => [.. bindings.Find(action)!.Keys.Select(ShortcutText.Format)];

    private static ShortcutBindings With(ShortcutBindings bindings, ShortcutAction action, params string[] keys) =>
        new(bindings.All.Select(binding => binding.Action == action ? new ShortcutBinding(action, keys.Select(Chord)) : binding));

    private static SettingsRead Read(string json)
    {
        Assert.True(SettingsJson.TryParse(json, out JsonObject? document));
        return SettingsJson.Read(document);
    }
}

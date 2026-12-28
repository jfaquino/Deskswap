using System.Text.Json.Nodes;
using Deskswap.Core.Input;

namespace Deskswap.Core.Tests;

/// <summary>Design §10 and m4-plan §2.3: the <c>settings.json</c> format, read field by field and merged on save.</summary>
public class SettingsJsonTests
{
    private const KeyModifiers WinCtrl = KeyModifiers.Win | KeyModifiers.Ctrl;

    private static readonly ShortcutAction Next = new(ShortcutCommand.NextDesktop);
    private static readonly ShortcutAction Overview = new(ShortcutCommand.ToggleOverview);

    [Fact]
    public void No_file_gives_the_defaults()
    {
        var read = SettingsJson.Read(null);

        Assert.Equal(DeskswapSettings.Default, read.Settings);
        Assert.Empty(read.Problems);
    }

    [Fact]
    public void The_defaults_round_trip()
    {
        var read = RoundTrip(DeskswapSettings.Default);

        Assert.Equal(DeskswapSettings.Default, read.Settings);
        Assert.Empty(read.Problems);
    }

    [Fact]
    public void Changed_settings_round_trip()
    {
        var settings = new DeskswapSettings
        {
            SlideAnimation = false,
            MinimizedWindows = MinimizedWindowPreview.AppIcon,
            OverviewButton = true,
            RestoreWindows = false,
            RestorePeriod = TimeSpan.FromMinutes(5),
            StartWithWindowsOffer = StartupOffer.Done,
            Shortcuts = Rebind(Next, new KeyChord(KeyModifiers.Win | KeyModifiers.Alt, VirtualKeys.Right)),
        };

        var read = RoundTrip(settings);

        Assert.Equal(settings, read.Settings);
        Assert.Empty(read.Problems);
    }

    [Fact]
    public void The_file_is_readable_text()
    {
        string json = SettingsJson.Serialize(SettingsJson.Write(DeskswapSettings.Default, SettingsJson.Read(null)));

        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"slideAnimation\": true", json, StringComparison.Ordinal);
        Assert.Contains("\"minimizedWindows\": \"lastContent\"", json, StringComparison.Ordinal);
        Assert.Contains("\"overviewButton\": false", json, StringComparison.Ordinal); // Off until the user wants it.
        Assert.Contains("\"restorePeriodSeconds\": 120", json, StringComparison.Ordinal);
        Assert.Contains("\"Win+Ctrl+Left\"", json, StringComparison.Ordinal);
        Assert.Contains("\"command\": \"goToDesktop\"", json, StringComparison.Ordinal);
        Assert.Contains("\"argument\": 3", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_field_gets_its_default()
    {
        var read = Read("""{ "schemaVersion": 1, "slideAnimation": false }""");

        Assert.False(read.Settings.SlideAnimation);
        Assert.Equal(DeskswapSettings.Default with { SlideAnimation = false }, read.Settings);
        Assert.Empty(read.Problems);
    }

    [Theory]
    [InlineData("slideAnimation", "\"no\"")]
    [InlineData("slideAnimation", "0")]
    [InlineData("minimizedWindows", "\"thumbnail\"")]
    [InlineData("minimizedWindows", "1")]
    [InlineData("overviewButton", "1")]
    [InlineData("restoreWindows", "null")]
    [InlineData("restorePeriodSeconds", "5")]
    [InlineData("restorePeriodSeconds", "99999")]
    [InlineData("restorePeriodSeconds", "12.5")]
    [InlineData("restorePeriodSeconds", "\"120\"")]
    [InlineData("startWithWindowsOffer", "true")]
    public void A_bad_field_falls_back_alone(string key, string badValue)
    {
        // Every field is set away from its default, so the others must still apply.
        var fields = new Dictionary<string, string>
        {
            ["slideAnimation"] = "false",
            ["minimizedWindows"] = "\"appIcon\"",
            ["overviewButton"] = "true",
            ["restoreWindows"] = "false",
            ["restorePeriodSeconds"] = "300",
            ["startWithWindowsOffer"] = "\"inTray\"",
        };
        fields[key] = badValue;

        var read = Read("{" + string.Join(",", fields.Select(field => $"\"{field.Key}\": {field.Value}")) + "}");

        var expected = new DeskswapSettings
        {
            SlideAnimation = key == "slideAnimation",
            MinimizedWindows = key == "minimizedWindows" ? MinimizedWindowPreview.LastContent : MinimizedWindowPreview.AppIcon,
            OverviewButton = key != "overviewButton",
            RestoreWindows = key == "restoreWindows",
            RestorePeriod = key == "restorePeriodSeconds" ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(5),
            StartWithWindowsOffer = key == "startWithWindowsOffer" ? StartupOffer.NotYet : StartupOffer.InTray,
        };
        Assert.Equal(expected, read.Settings);
        Assert.Single(read.Problems);
    }

    [Fact]
    public void A_shortcut_with_unreadable_keys_gets_its_default_and_the_others_apply()
    {
        var read = Read("""
            {
              "shortcuts": [
                { "command": "nextDesktop", "keys": ["Win+Ctrl+Banana"] },
                { "command": "previousDesktop", "keys": ["Win+Alt+Left"] }
              ]
            }
            """);

        Assert.Equal(ShortcutBindings.Defaults.Find(Next), read.Settings.Shortcuts.Find(Next));
        Assert.Equal(
            [new KeyChord(KeyModifiers.Win | KeyModifiers.Alt, VirtualKeys.Left)],
            read.Settings.Shortcuts.Find(new ShortcutAction(ShortcutCommand.PreviousDesktop))!.Keys);
        Assert.Single(read.Problems);
    }

    [Fact]
    public void Shortcuts_that_are_not_a_list_all_get_their_defaults()
    {
        var read = Read("""{ "shortcuts": "Win+Ctrl+Left", "slideAnimation": false }""");

        Assert.Equal(ShortcutBindings.Defaults, read.Settings.Shortcuts);
        Assert.False(read.Settings.SlideAnimation);
        Assert.Single(read.Problems);
    }

    [Fact]
    public void An_empty_keys_list_means_unbound()
    {
        var read = Read("""{ "shortcuts": [ { "command": "toggleOverview", "keys": [] } ] }""");

        Assert.Empty(read.Settings.Shortcuts.Find(Overview)!.Keys);
        Assert.False(read.Settings.Shortcuts.ToMap().TryGetAction(new KeyChord(KeyModifiers.Win, VirtualKeys.Tab), out _));
    }

    [Fact]
    public void A_new_command_gets_its_defaults_unless_they_are_taken()
    {
        // A file from a version without the overview command, where the user put "next desktop" on Win+Tab.
        var read = Read("""{ "shortcuts": [ { "command": "nextDesktop", "keys": ["Win+Tab"] } ] }""");

        Assert.Empty(read.Settings.Shortcuts.Find(Overview)!.Keys);
        Assert.Equal([Overview], read.LeftUnbound);
        Assert.Equal(ShortcutBindings.Defaults.Find(new ShortcutAction(ShortcutCommand.AddDesktop)), read.Settings.Shortcuts.Find(new ShortcutAction(ShortcutCommand.AddDesktop)));
    }

    [Fact]
    public void A_new_command_left_unbound_is_saved_unbound()
    {
        var read = Read("""{ "shortcuts": [ { "command": "nextDesktop", "keys": ["Win+Tab"] } ] }""");

        var again = SettingsJson.Read(Parse(SettingsJson.Serialize(SettingsJson.Write(read.Settings, read))));

        Assert.Empty(again.Settings.Shortcuts.Find(Overview)!.Keys);
        Assert.Empty(again.LeftUnbound);
    }

    [Fact]
    public void Unknown_keys_survive_a_save()
    {
        var read = Read("""
            {
              "schemaVersion": 1,
              "groupByApp": true,
              "future": { "nested": [1, 2, 3] },
              "shortcuts": [
                { "command": "goToWorkspace", "argument": 2, "keys": ["Win+Alt+2"], "note": "from a newer build" },
                { "command": "nextDesktop", "keys": ["Win+Ctrl+Right"], "extra": "kept" }
              ]
            }
            """);

        var written = SettingsJson.Write(read.Settings with { SlideAnimation = false }, read);

        Assert.True(written["groupByApp"]!.GetValue<bool>());
        Assert.Equal("[1,2,3]", written["future"]!["nested"]!.ToJsonString());
        var entries = written["shortcuts"]!.AsArray();
        Assert.Equal("goToWorkspace", entries[0]!["command"]!.GetValue<string>());
        Assert.Equal("from a newer build", entries[0]!["note"]!.GetValue<string>());
        Assert.Equal("kept", entries[1]!["extra"]!.GetValue<string>());
        Assert.False(written["slideAnimation"]!.GetValue<bool>());
    }

    [Fact]
    public void An_unreadable_value_survives_a_save_unless_that_setting_changed()
    {
        var read = Read("""{ "minimizedWindows": "fromANewerBuild", "restorePeriodSeconds": 5 }""");

        var unchanged = SettingsJson.Write(read.Settings with { SlideAnimation = false }, read);
        var changed = SettingsJson.Write(read.Settings with { MinimizedWindows = MinimizedWindowPreview.AppIcon }, read);

        Assert.Equal("fromANewerBuild", unchanged["minimizedWindows"]!.GetValue<string>());
        Assert.Equal(5, unchanged["restorePeriodSeconds"]!.GetValue<int>());
        Assert.Equal("appIcon", changed["minimizedWindows"]!.GetValue<string>());
    }

    [Fact]
    public void A_changed_shortcut_replaces_its_entry_in_place()
    {
        var read = Read("""
            {
              "shortcuts": [
                { "command": "previousDesktop", "keys": ["Win+Ctrl+Left"] },
                { "command": "nextDesktop", "keys": ["Win+Ctrl+Right"] }
              ]
            }
            """);
        var rebound = new ShortcutBinding(Next, [new KeyChord(WinCtrl, VirtualKeys.Digit(0))]);
        var settings = read.Settings with
        {
            Shortcuts = new ShortcutBindings(read.Settings.Shortcuts.All.Select(binding => binding.Action == Next ? rebound : binding)),
        };

        var entries = SettingsJson.Write(settings, read)["shortcuts"]!.AsArray();

        Assert.Equal("nextDesktop", entries[1]!["command"]!.GetValue<string>());
        Assert.Equal(["Win+Ctrl+0"], entries[1]!["keys"]!.AsArray().Select(key => key!.GetValue<string>()));
        Assert.Equal(ShortcutBindings.Defaults.All.Count, entries.Count); // The rest were added once, at the end.
    }

    [Fact]
    public void A_newer_schema_version_is_kept()
    {
        var read = Read("""{ "schemaVersion": 7 }""");

        Assert.Equal(7, SettingsJson.Write(read.Settings, read)["schemaVersion"]!.GetValue<int>());
    }

    [Fact]
    public void Writing_does_not_change_what_was_read()
    {
        var read = Read("""{ "slideAnimation": true }""");

        _ = SettingsJson.Write(read.Settings with { SlideAnimation = false }, read);

        Assert.True(read.Document["slideAnimation"]!.GetValue<bool>());
        Assert.False(read.Document.ContainsKey("shortcuts"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("{ \"slideAnimation\": ")]
    [InlineData("[1, 2]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("{ \"slideAnimation\": true, \"slideAnimation\": false }")]
    public void Text_that_is_not_a_json_object_is_corrupt(string text)
    {
        Assert.False(SettingsJson.TryParse(text, out _));
    }

    [Fact]
    public void Comments_and_trailing_commas_from_hand_edits_are_accepted()
    {
        var read = Read("""
            {
              // Turned off by hand.
              "slideAnimation": false,
            }
            """);

        Assert.False(read.Settings.SlideAnimation);
    }

    private static SettingsRead RoundTrip(DeskswapSettings settings) =>
        SettingsJson.Read(Parse(SettingsJson.Serialize(SettingsJson.Write(settings, SettingsJson.Read(null)))));

    private static SettingsRead Read(string json) => SettingsJson.Read(Parse(json));

    private static JsonObject Parse(string json)
    {
        Assert.True(SettingsJson.TryParse(json, out var document));
        return document;
    }

    private static ShortcutBindings Rebind(ShortcutAction action, KeyChord chord) =>
        new(ShortcutBindings.Defaults.All.Select(binding => binding.Action == action ? new ShortcutBinding(action, [chord]) : binding));
}

using Deskswap.Core.Input;

namespace Deskswap.Core.Tests;

/// <summary>Design §6.1, §10 and m4-plan §2.3: the user's shortcuts and how an upgrade completes them.</summary>
public class ShortcutBindingsTests
{
    private const KeyModifiers WinCtrl = KeyModifiers.Win | KeyModifiers.Ctrl;

    private static readonly ShortcutAction Next = new(ShortcutCommand.NextDesktop);
    private static readonly ShortcutAction Previous = new(ShortcutCommand.PreviousDesktop);
    private static readonly ShortcutAction Overview = new(ShortcutCommand.ToggleOverview);

    [Fact]
    public void Defaults_are_the_default_map()
    {
        var map = ShortcutBindings.Defaults.ToMap();

        Assert.Equal(ShortcutMap.Defaults.Bindings.Count, map.Bindings.Count);
        foreach (var (chord, action) in ShortcutMap.Defaults.Bindings)
        {
            Assert.Equal(action, map.Bindings[chord]);
        }
    }

    [Fact]
    public void Defaults_have_one_binding_per_action_with_all_its_keys_first_named_first()
    {
        var overview = ShortcutBindings.Defaults.Find(Overview);

        Assert.NotNull(overview);
        Assert.Equal([new KeyChord(KeyModifiers.Win, VirtualKeys.Tab), new KeyChord(WinCtrl, VirtualKeys.Up)], overview.Keys);
        Assert.Equal(ShortcutBindings.Defaults.All.Count, ShortcutBindings.Defaults.All.Select(binding => binding.Action).Distinct().Count());
        Assert.DoesNotContain(ShortcutBindings.Defaults.All, binding => binding.Action.Command == ShortcutCommand.CloseOverview);
    }

    [Fact]
    public void A_command_missing_from_the_file_gets_its_default_keys()
    {
        var saved = ShortcutBindings.Defaults.All.Where(binding => binding.Action != Overview);

        var merged = ShortcutBindings.Merge(saved, ShortcutBindings.Defaults, out var unbound);

        Assert.Equal(ShortcutBindings.Defaults, merged);
        Assert.Empty(unbound);
    }

    [Fact]
    public void A_new_command_whose_default_keys_are_taken_starts_unbound()
    {
        // The user moved "next desktop" to Win+Tab, one of the overview's default keys; the overview is new.
        var saved = ShortcutBindings.Defaults.All
            .Where(binding => binding.Action != Overview)
            .Select(binding => binding.Action == Next ? new ShortcutBinding(Next, [new KeyChord(KeyModifiers.Win, VirtualKeys.Tab)]) : binding);

        var merged = ShortcutBindings.Merge(saved, ShortcutBindings.Defaults, out var unbound);

        Assert.Empty(merged.Find(Overview)!.Keys);
        Assert.Equal([Overview], unbound);
        Assert.True(merged.ToMap().TryGetAction(new KeyChord(KeyModifiers.Win, VirtualKeys.Tab), out var action));
        Assert.Equal(Next, action);
    }

    [Fact]
    public void Saved_bindings_are_never_changed_even_when_they_differ_from_the_defaults()
    {
        var custom = new ShortcutBinding(Previous, [new KeyChord(KeyModifiers.Win | KeyModifiers.Alt, VirtualKeys.Left)]);
        var unboundNext = new ShortcutBinding(Next, []);

        var merged = ShortcutBindings.Merge([custom, unboundNext], ShortcutBindings.Defaults, out _);

        Assert.Equal(custom, merged.Find(Previous));
        Assert.Equal(unboundNext, merged.Find(Next));
        Assert.False(merged.ToMap().TryGetAction(new KeyChord(WinCtrl, VirtualKeys.Right), out _));
    }

    [Fact]
    public void A_saved_action_without_a_default_is_kept()
    {
        var twelve = new ShortcutBinding(new ShortcutAction(ShortcutCommand.GoToDesktop, 12), [new KeyChord(WinCtrl | KeyModifiers.Alt, 0x32)]);

        var merged = ShortcutBindings.Merge([twelve], ShortcutBindings.Defaults, out _);

        Assert.Equal(twelve, merged.Find(twelve.Action));
        Assert.Equal(ShortcutBindings.Defaults.All.Count + 1, merged.All.Count);
    }

    [Fact]
    public void A_chord_bound_twice_triggers_the_first_action()
    {
        var chord = new KeyChord(WinCtrl, VirtualKeys.Left);
        var bindings = new ShortcutBindings([new ShortcutBinding(Previous, [chord]), new ShortcutBinding(Next, [chord])]);

        Assert.True(bindings.ToMap().TryGetAction(chord, out var action));
        Assert.Equal(Previous, action);
    }

    [Theory]
    [InlineData(ShortcutCommand.CloseOverview, 0)]
    [InlineData(ShortcutCommand.GoToDesktop, 0)]
    [InlineData(ShortcutCommand.GoToDesktop, 17)]
    [InlineData(ShortcutCommand.NextDesktop, 1)]
    [InlineData((ShortcutCommand)999, 0)]
    public void Unbindable_actions_are_rejected(ShortcutCommand command, int argument)
    {
        var action = new ShortcutAction(command, argument);

        Assert.False(ShortcutBindings.IsBindable(action));
        Assert.Throws<ArgumentException>(() => new ShortcutBindings([new ShortcutBinding(action, [])]));
    }

    [Fact]
    public void Bindings_compare_by_value()
    {
        var a = new ShortcutBinding(Next, [new KeyChord(WinCtrl, VirtualKeys.Right)]);
        var b = new ShortcutBinding(Next, [new KeyChord(WinCtrl, VirtualKeys.Right)]);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(new ShortcutBindings([a]), new ShortcutBindings([b]));
        Assert.NotEqual(a, new ShortcutBinding(Next, []));
    }
}

using Deskswap.Core.Input;

namespace Deskswap.Core.Tests;

/// <summary>Design §6.1: default shortcuts and how the hook treats key events.</summary>
public class ShortcutMatcherTests
{
    private const int E = 0x45;
    private const KeyModifiers CtrlAlt = KeyModifiers.Ctrl | KeyModifiers.Alt;
    private const KeyModifiers WinCtrlHeld = KeyModifiers.Win | KeyModifiers.Ctrl;

    private readonly ShortcutMatcher _matcher = new(ShortcutMap.Defaults);

    [Fact]
    public void Win_Ctrl_Right_triggers_next_desktop_and_suppresses_start_menu()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);

        var decision = _matcher.OnKey(VirtualKeys.Right, isDown: true);

        Assert.True(decision.Swallow);
        Assert.Equal(new ShortcutAction(ShortcutCommand.NextDesktop), decision.Action);
        Assert.True(decision.SuppressStartMenu);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void Win_Ctrl_digit_goes_to_that_desktop(int n)
    {
        Press(VirtualKeys.RightWin);
        Press(VirtualKeys.RightControl);

        var decision = _matcher.OnKey(VirtualKeys.Digit(n), isDown: true);

        Assert.Equal(new ShortcutAction(ShortcutCommand.GoToDesktop, n), decision.Action);
    }

    [Fact]
    public void Win_Tab_opens_the_overview_instead_of_task_view()
    {
        Press(VirtualKeys.LeftWin);

        var decision = _matcher.OnKey(VirtualKeys.Tab, isDown: true);

        Assert.True(decision.Swallow);
        Assert.Equal(new ShortcutAction(ShortcutCommand.ToggleOverview), decision.Action);
        Assert.True(decision.SuppressStartMenu);
    }

    [Fact]
    public void Win_Ctrl_Up_opens_the_overview()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);

        Assert.Equal(new ShortcutAction(ShortcutCommand.ToggleOverview), _matcher.OnKey(VirtualKeys.Up, isDown: true).Action);
    }

    [Fact]
    public void Win_Ctrl_Down_opens_the_app_windows_view()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);

        Assert.Equal(new ShortcutAction(ShortcutCommand.ToggleAppWindows), _matcher.OnKey(VirtualKeys.Down, isDown: true).Action);
    }

    [Fact]
    public void Esc_closes_the_overview_only_while_it_is_open()
    {
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.Escape, isDown: true));
        _matcher.OnKey(VirtualKeys.Escape, isDown: false);

        _matcher.Map = ShortcutMap.Defaults.WhileOverviewOpen();
        var decision = _matcher.OnKey(VirtualKeys.Escape, isDown: true);

        Assert.True(decision.Swallow);
        Assert.Equal(new ShortcutAction(ShortcutCommand.CloseOverview), decision.Action);
        Assert.False(decision.SuppressStartMenu);
    }

    [Fact]
    public void Ctrl_Esc_is_left_alone_while_the_overview_is_open()
    {
        var matcher = new ShortcutMatcher(ShortcutMap.Defaults.WhileOverviewOpen());
        matcher.OnKey(VirtualKeys.LeftControl, isDown: true);

        Assert.Equal(KeyDecision.PassThrough, matcher.OnKey(VirtualKeys.Escape, isDown: true));
    }

    [Fact]
    public void Alt_Tab_is_left_alone()
    {
        Press(VirtualKeys.LeftMenu);

        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.Tab, isDown: true));
    }

    [Fact]
    public void Release_of_a_swallowed_key_is_swallowed_too()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        _matcher.OnKey(VirtualKeys.Left, isDown: true);

        var release = _matcher.OnKey(VirtualKeys.Left, isDown: false);

        Assert.True(release.Swallow);
        Assert.Null(release.Action);
    }

    [Fact]
    public void Auto_repeat_is_swallowed_without_repeating_the_action()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        _matcher.OnKey(VirtualKeys.Right, isDown: true);

        var repeat = _matcher.OnKey(VirtualKeys.Right, isDown: true);

        Assert.True(repeat.Swallow);
        Assert.Null(repeat.Action);
    }

    [Fact]
    public void Extra_modifier_does_not_match_a_shorter_chord()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        Press(VirtualKeys.LeftMenu);

        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.Right, isDown: true));
    }

    [Fact]
    public void Modifiers_and_unbound_keys_pass_through()
    {
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.LeftWin, isDown: true));
        const int E = 0x45; // Win+E (File Explorer) isn't Deskswap's.
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(E, isDown: true));
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(E, isDown: false));
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.LeftWin, isDown: false));
    }

    [Fact]
    public void Released_modifier_no_longer_counts()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        _matcher.OnKey(VirtualKeys.LeftControl, isDown: false);

        Assert.Equal(KeyModifiers.Win, _matcher.HeldModifiers);
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.Right, isDown: true));
    }

    [Fact]
    public void Shortcut_without_win_or_alt_opens_no_menu_to_suppress()
    {
        var map = new ShortcutMap(new Dictionary<KeyChord, ShortcutAction>
        {
            [new(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeys.Right)] = new(ShortcutCommand.NextDesktop),
        });
        var matcher = new ShortcutMatcher(map);
        matcher.OnKey(VirtualKeys.LeftControl, isDown: true);
        matcher.OnKey(VirtualKeys.LeftShift, isDown: true);

        var decision = matcher.OnKey(VirtualKeys.Right, isDown: true);

        Assert.NotNull(decision.Action);
        Assert.False(decision.SuppressStartMenu);
    }

    [Fact]
    public void Reset_forgets_held_keys()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);

        _matcher.Reset();

        Assert.Equal(KeyModifiers.None, _matcher.HeldModifiers);
    }

    [Fact]
    public void ShortcutMap_rejects_modifier_as_main_key_and_chords_without_modifiers()
    {
        Assert.Throws<ArgumentException>(() => new ShortcutMap(new Dictionary<KeyChord, ShortcutAction>
        {
            [new(KeyModifiers.Win, VirtualKeys.LeftControl)] = new(ShortcutCommand.NextDesktop),
        }));
        Assert.Throws<ArgumentException>(() => new ShortcutMap(new Dictionary<KeyChord, ShortcutAction>
        {
            [new(KeyModifiers.None, VirtualKeys.Right)] = new(ShortcutCommand.NextDesktop),
        }));
    }

    [Fact]
    public void Defaults_bind_every_m1_command()
    {
        var commands = ShortcutMap.Defaults.Bindings.Values.Select(a => a.Command).ToHashSet();

        Assert.Equal(Enum.GetValues<ShortcutCommand>().Where(c => c != ShortcutCommand.CloseOverview).ToHashSet(), commands);
        Assert.Equal(9, ShortcutMap.Defaults.Bindings.Values.Count(a => a.Command == ShortcutCommand.GoToDesktop));
        Assert.Equal(9, ShortcutMap.Defaults.Bindings.Values.Count(a => a.Command == ShortcutCommand.MoveWindowToDesktop));
    }

    [Fact]
    public void Shortcuts_work_after_pause_even_if_releases_were_missed()
    {
        // Win+Ctrl+Shift+F12 pauses; the hook stops matching before the keys are released.
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        Press(VirtualKeys.LeftShift);
        Assert.Equal(new ShortcutAction(ShortcutCommand.TogglePause), _matcher.OnKey(VirtualKeys.F12, isDown: true).Action);

        // After resuming, the physical keyboard says only Win+Ctrl are held.
        var decision = _matcher.OnKey(VirtualKeys.Right, isDown: true, physicalModifiers: KeyModifiers.Win | KeyModifiers.Ctrl);

        Assert.Equal(new ShortcutAction(ShortcutCommand.NextDesktop), decision.Action);
    }

    [Fact]
    public void Key_whose_release_was_missed_is_not_swallowed_on_its_next_plain_press()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        Press(VirtualKeys.LeftShift);
        _matcher.OnKey(VirtualKeys.F12, isDown: true);

        var plainF12 = _matcher.OnKey(VirtualKeys.F12, isDown: true, physicalModifiers: KeyModifiers.None);

        Assert.Equal(KeyDecision.PassThrough, plainF12);
    }

    [Fact]
    public void Observe_keeps_state_current_while_matching_is_off()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        _matcher.OnKey(VirtualKeys.Right, isDown: true);

        _matcher.Observe(VirtualKeys.Right, isDown: false);
        _matcher.Observe(VirtualKeys.LeftControl, isDown: false);
        _matcher.Observe(VirtualKeys.LeftWin, isDown: false);

        Assert.Equal(KeyModifiers.None, _matcher.HeldModifiers);
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(VirtualKeys.Right, isDown: true));
    }

    [Fact]
    public void Paused_map_only_matches_the_pause_toggle()
    {
        var paused = new ShortcutMatcher(ShortcutMap.Defaults.Only(ShortcutCommand.TogglePause));
        paused.OnKey(VirtualKeys.LeftWin, isDown: true);
        paused.OnKey(VirtualKeys.LeftControl, isDown: true);

        Assert.Equal(KeyDecision.PassThrough, paused.OnKey(VirtualKeys.Right, isDown: true));
        paused.OnKey(VirtualKeys.LeftShift, isDown: true);
        Assert.Equal(new ShortcutAction(ShortcutCommand.TogglePause), paused.OnKey(VirtualKeys.F12, isDown: true).Action);
    }

    [Fact]
    public void Win_Ctrl_Shift_Right_moves_the_window_and_Win_Ctrl_Shift_P_pins_it()
    {
        Press(VirtualKeys.LeftWin);
        Press(VirtualKeys.LeftControl);
        Press(VirtualKeys.LeftShift);

        Assert.Equal(new ShortcutAction(ShortcutCommand.MoveWindowToNextDesktop), _matcher.OnKey(VirtualKeys.Right, isDown: true).Action);
        Assert.Equal(new ShortcutAction(ShortcutCommand.MoveWindowToDesktop, 3), _matcher.OnKey(VirtualKeys.Digit(3), isDown: true).Action);
        Assert.Equal(new ShortcutAction(ShortcutCommand.TogglePinWindow), _matcher.OnKey(VirtualKeys.P, isDown: true).Action);
    }

    [Fact]
    public void While_recording_a_shortcut_goes_to_the_editor_instead_of_running()
    {
        var decision = _matcher.OnKey(VirtualKeys.Right, isDown: true, WinCtrlHeld, recording: true);

        Assert.True(decision.Swallow);
        Assert.Null(decision.Action);
        Assert.True(decision.SuppressStartMenu);
        Assert.Equal(new KeyChord(WinCtrlHeld, VirtualKeys.Right), decision.Recorded);
        Assert.True(_matcher.OnKey(VirtualKeys.Right, isDown: false).Swallow);
    }

    [Fact]
    public void A_recorded_key_still_held_does_nothing_until_it_is_pressed_again()
    {
        const int K = 0x4B;
        _matcher.OnKey(K, isDown: true, WinCtrlHeld, recording: true);

        // Auto-repeat, while recording and after it ended: not recorded twice, and Windows doesn't get it either.
        Assert.Equal(new KeyDecision(true, null, false), _matcher.OnKey(K, isDown: true, WinCtrlHeld, recording: true));
        Assert.Equal(new KeyDecision(true, null, false), _matcher.OnKey(K, isDown: true, WinCtrlHeld));

        _matcher.OnKey(K, isDown: false);
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(K, isDown: true, WinCtrlHeld));
    }

    [Fact]
    public void The_pause_toggle_works_while_recording()
    {
        var decision = _matcher.OnKey(VirtualKeys.F12, isDown: true, WinCtrlHeld | KeyModifiers.Shift, recording: true);

        Assert.Equal(new ShortcutAction(ShortcutCommand.TogglePause), decision.Action);
        Assert.Null(decision.Recorded);
    }

    [Theory]
    [InlineData(VirtualKeys.Escape, KeyModifiers.None)]
    [InlineData(VirtualKeys.Tab, KeyModifiers.Shift)]
    [InlineData(0x4B, KeyModifiers.None)]
    public void Keys_without_Win_Ctrl_or_Alt_reach_the_window_while_recording(int key, KeyModifiers held) =>
        Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(key, isDown: true, held, recording: true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Typing_with_AltGr_is_not_a_Ctrl_Alt_shortcut(bool recording)
    {
        var matcher = CtrlAltE();
        PressAltGr(matcher);

        Assert.Equal(KeyDecision.PassThrough, matcher.OnKey(E, isDown: true, CtrlAlt, recording));
        Assert.Equal(KeyDecision.PassThrough, matcher.OnKey(E, isDown: true, CtrlAlt | KeyModifiers.Shift, recording));
    }

    [Theory]
    [InlineData(VirtualKeys.LeftControl, VirtualKeys.LeftMenu)]
    [InlineData(VirtualKeys.LeftControl, VirtualKeys.RightMenu)]
    [InlineData(VirtualKeys.RightControl, VirtualKeys.RightMenu)]
    public void A_held_Ctrl_with_either_Alt_is_a_Ctrl_Alt_shortcut(int ctrl, int alt)
    {
        var matcher = CtrlAltE();
        matcher.OnKey(ctrl, isDown: true, scanCode: 0x1D);
        matcher.OnKey(alt, isDown: true, scanCode: 0x38);

        Assert.Equal(new ShortcutAction(ShortcutCommand.NextDesktop), matcher.OnKey(E, isDown: true, CtrlAlt).Action);
        Assert.Equal(new KeyChord(CtrlAlt, 0x4B), matcher.OnKey(0x4B, isDown: true, CtrlAlt, recording: true).Recorded);
    }

    [Fact]
    public void Ctrl_and_Alt_work_after_AltGr_was_used_even_if_its_release_was_missed()
    {
        var matcher = CtrlAltE();
        PressAltGr(matcher);
        matcher.OnKey(VirtualKeys.LeftControl, isDown: true, scanCode: 0x1D);

        Assert.NotNull(matcher.OnKey(E, isDown: true, CtrlAlt).Action);
    }

    [Fact]
    public void With_Win_held_AltGr_counts_as_Alt()
    {
        var chord = new KeyChord(KeyModifiers.Win | KeyModifiers.Alt, VirtualKeys.Right);
        var matcher = new ShortcutMatcher(new ShortcutMap(new Dictionary<KeyChord, ShortcutAction> { [chord] = new(ShortcutCommand.NextDesktop) }));
        PressAltGr(matcher);

        Assert.NotNull(matcher.OnKey(VirtualKeys.Right, isDown: true, KeyModifiers.Win | CtrlAlt).Action);
        matcher.OnKey(VirtualKeys.Right, isDown: false);
        Assert.Equal(chord, matcher.OnKey(VirtualKeys.Right, isDown: true, KeyModifiers.Win | CtrlAlt, recording: true).Recorded);
    }

    [Fact]
    public void A_shortcut_with_Alt_keeps_the_menu_of_the_window_in_use_closed() =>
        Assert.True(CtrlAltE().OnKey(E, isDown: true, CtrlAlt).SuppressStartMenu);

    [Fact]
    public void Recording_with_Alt_keeps_the_windows_menu_closed() =>
        Assert.True(_matcher.OnKey(0x4B, isDown: true, KeyModifiers.Ctrl | KeyModifiers.Alt, recording: true).SuppressStartMenu);

    private static ShortcutMatcher CtrlAltE() =>
        new(new ShortcutMap(new Dictionary<KeyChord, ShortcutAction> { [new(CtrlAlt, E)] = new(ShortcutCommand.NextDesktop) }));

    /// <summary>What Windows sends for right Alt on a layout with AltGr.</summary>
    private static void PressAltGr(ShortcutMatcher matcher)
    {
        matcher.OnKey(VirtualKeys.LeftControl, isDown: true, scanCode: ShortcutMatcher.AltGrCtrlScanCode);
        matcher.OnKey(VirtualKeys.RightMenu, isDown: true, scanCode: 0x38);
    }

    private void Press(int key) => Assert.Equal(KeyDecision.PassThrough, _matcher.OnKey(key, isDown: true));
}

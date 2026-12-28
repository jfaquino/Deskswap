using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>
/// Design §5.3 and m4-plan §2.1.3: where windows recognized after a reboot go, with the real pool. Six desktops; the left
/// monitor shows 1 and the right one 2.
/// </summary>
public class LayoutRestoreTests
{
    private const string ChromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private static readonly LaunchPress TaskbarClick = new(IsEnter: false, new PressedWindow("explorer", "Shell_TrayWnd", IsShell: true, HasKeyboard: false, HasOrdinaryWindow: false));
    private static readonly ScreenRect SavedBounds = new(100, 100, 900, 700);
    private static readonly SessionStamp Yesterday = new(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
    private static readonly SessionStamp Today = new(DateTimeOffset.UnixEpoch.AddDays(1), DateTimeOffset.UnixEpoch.AddDays(1));

    // ---------------------------------------------------------------- when a restore runs

    [Fact]
    public void It_runs_only_for_a_layout_of_another_sign_in_with_the_setting_on()
    {
        var saved = new Scene([On(3, Chrome("Inbox"))]).Saved;

        Assert.NotNull(LayoutRestore.Start(saved, Today, DeskswapSettings.Default, TimeSpan.Zero));
        Assert.NotNull(LayoutRestore.Start(saved with { TakenIn = null }, Today, DeskswapSettings.Default, TimeSpan.Zero));
        Assert.Null(LayoutRestore.Start(saved, Yesterday, DeskswapSettings.Default, TimeSpan.Zero));
        Assert.Null(LayoutRestore.Start(saved, Today, DeskswapSettings.Default with { RestoreWindows = false }, TimeSpan.Zero));
        Assert.Null(LayoutRestore.Start(saved with { Windows = [] }, Today, DeskswapSettings.Default, TimeSpan.Zero));
        Assert.Null(LayoutRestore.Start(null, Today, DeskswapSettings.Default, TimeSpan.Zero));
    }

    // ---------------------------------------------------------------- where windows go

    [Fact]
    public void Windows_open_at_start_go_to_their_desktops()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News")), On(4, Chrome("Docs"))]);
        scene.Open(1, Chrome("News"), Left);
        scene.Open(2, Chrome("Docs"), Left);
        scene.Open(3, Chrome("Inbox"), Left);

        var changes = scene.Pass(0, ReconcileMode.Enforce);

        Assert.Equal((3, 4, 1), (scene.DesktopOf(1), scene.DesktopOf(2), scene.DesktopOf(3)));
        Assert.Equal([W(1), W(2)], changes.Hide);
        Assert.Empty(changes.Relocations);
        Assert.Null(changes.Focus);
        Assert.Equal((1, 2), scene.Shown);
    }

    [Fact]
    public void A_window_travels_to_the_monitor_showing_its_desktop_with_its_saved_rectangle()
    {
        var scene = new Scene([On(2, Chrome("Inbox", Right))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("Inbox"), Left);

        var changes = scene.Pass(1);

        Assert.Equal([new WindowRelocation(W(1), Left, Right, SavedBounds)], changes.Relocations);
        Assert.Empty(changes.Hide);
        Assert.Empty(changes.Show); // It is on screen: it moves after the pass, without waiting for its app.
    }

    [Fact]
    public void Without_a_travel_its_rectangle_is_left_to_the_app()
    {
        var scene = new Scene([On(1, Chrome("Inbox", Left))]);
        scene.Open(1, Chrome("Inbox"), Left);

        Assert.Equal(PoolChanges.None, scene.Pass(0, ReconcileMode.Enforce));
    }

    [Fact]
    public void A_desktop_shown_on_another_monitor_than_it_was_saved_on_scales_the_window()
    {
        var scene = new Scene([On(2, Chrome("Inbox", Left))]);
        scene.Open(1, Chrome("Inbox"), Left);

        Assert.Equal([new WindowRelocation(W(1), Left, Right)], scene.Pass(0, ReconcileMode.Enforce).Relocations);
    }

    [Fact]
    public void A_window_of_a_hidden_desktop_waits_on_the_monitor_that_last_showed_it()
    {
        var scene = new Scene([On(3, Chrome("Inbox", Right))], lastMonitorOf3: Right);
        scene.Open(1, Chrome("Inbox"), Left);

        var changes = scene.Pass(0, ReconcileMode.Enforce);

        Assert.Equal([W(1)], changes.Hide);
        Assert.Equal([new WindowRelocation(W(1), Left, Right, SavedBounds)], changes.Relocations);
    }

    [Fact]
    public void A_pinned_window_comes_back_pinned_on_its_monitor()
    {
        var scene = new Scene([Pinned(Chrome("Inbox", Right))]);
        scene.Open(1, Chrome("Inbox"), Left);

        var changes = scene.Pass(0, ReconcileMode.Enforce);

        Assert.True(scene.Pool.IsPinned(W(1)));
        Assert.Equal([new WindowRelocation(W(1), Left, Right, SavedBounds)], changes.Relocations);
    }

    [Fact]
    public void A_window_pinned_on_a_monitor_that_is_gone_is_pinned_where_it_opened()
    {
        var scene = new Scene([Pinned(Chrome("Inbox", Third))]);
        scene.Open(1, Chrome("Inbox"), Left);

        Assert.Equal(PoolChanges.None, scene.Pass(0, ReconcileMode.Enforce));
        Assert.True(scene.Pool.IsPinned(W(1)));
    }

    [Fact]
    public void A_window_nobody_saved_stays_on_the_desktop_where_it_opened()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Open(1, Other("Editor"), Right);

        Assert.Equal(PoolChanges.None, scene.Pass(0, ReconcileMode.Enforce));
        Assert.Equal(2, scene.DesktopOf(1));
    }

    [Fact]
    public void Windows_trade_places_as_their_titles_settle()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("New Tab"), Left);
        scene.Open(2, Chrome("New Tab"), Left);
        scene.Pass(1);
        Assert.Equal((1, 3), (scene.DesktopOf(1), scene.DesktopOf(2)));

        scene.Rename(1, "News");
        scene.Rename(2, "Inbox");
        var changes = scene.Pass(3);

        Assert.Equal((3, 1), (scene.DesktopOf(1), scene.DesktopOf(2)));
        Assert.Equal([W(1)], changes.Hide);
        Assert.Equal([W(2)], changes.Show);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_that_loses_its_match_goes_back_to_where_it_opened(bool wasPinned)
    {
        var scene = new Scene([wasPinned ? Pinned(Chrome("Inbox", Right)) : On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("New Tab"), Left);
        scene.Pass(1);
        Assert.Equal(wasPinned, scene.Pool.IsPinned(W(1)));

        scene.Open(2, Chrome("Inbox"), Left);
        scene.Pass(2);

        Assert.Equal(1, scene.DesktopOf(1));
        Assert.False(scene.Pool.IsPinned(W(1)));
        Assert.Equal((Left, true), scene.Where(1));
        Assert.True(wasPinned ? scene.Pool.IsPinned(W(2)) : scene.DesktopOf(2) == 3);
    }

    // ---------------------------------------------------------------- an app the user just opened

    [Fact]
    public void After_the_period_an_app_opened_onto_a_hidden_desktop_is_followed_there()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("Inbox"), Right);
        scene.Foreground = W(1);

        var changes = scene.Pass(300);

        Assert.Equal((1, 3), scene.Shown);
        Assert.Equal(new FocusRequest(Right), changes.Focus);
        Assert.DoesNotContain(W(1), changes.Hide);
    }

    [Fact]
    public void During_the_period_an_app_nobody_clicked_for_is_not_followed()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("Inbox"), Right);
        scene.Foreground = W(1);

        Assert.Equal([W(1)], scene.Pass(30).Hide);

        Assert.Equal((1, 2), scene.Shown);
        scene.Pass(31);
        Assert.Equal((1, 2), scene.Shown);
    }

    [Theory]
    [InlineData(25, true)]
    [InlineData(19, false)]
    public void During_the_period_a_launch_press_shortly_before_means_the_user_opened_it(double pressedAt, bool followed)
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(pressedAt);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);

        scene.Pass(30);

        Assert.Equal(followed ? (3, 2) : (1, 2), scene.Shown);
    }

    [Fact]
    public void During_the_period_a_press_in_another_app_does_not_count()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Open(9, Other("Editor"), Left);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.PressInApp(28, on: 9);
        scene.PressInApp(29);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);

        Assert.Equal([W(1)], scene.Pass(30).Hide);
        Assert.Equal((1, 2), scene.Shown);
    }

    [Fact]
    public void Working_in_another_app_while_it_opens_does_not_undo_the_launch()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(25);
        scene.PressInApp(27);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);

        var launch = scene.Launch(30);

        Assert.Equal(new RestoreLaunch(W(1), Left, TaskbarClick, TimeSpan.FromSeconds(5)), launch);
        Assert.Equal("click in explorer (Shell_TrayWnd) 5.0 s before", launch!.DescribeReason());
    }

    [Fact]
    public void After_the_period_the_reason_is_the_period()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(299);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);

        Assert.Equal("in front after the restore period", scene.Launch(300)?.DescribeReason());
    }

    [Fact]
    public void One_press_opens_one_app()
    {
        var scene = new Scene([On(3, Chrome("Inbox")), On(4, Other("Editor")), On(5, Other("Player"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(20);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Open(2, Other("Editor"), Right);
        scene.Foreground = W(1);
        scene.Pass(21);
        Assert.Equal((3, 2), scene.Shown);

        scene.Foreground = W(2); // Appeared with it.
        scene.Pass(22);
        scene.Open(3, Other("Player"), Right); // Appears later.
        scene.Foreground = W(3);
        scene.Pass(23);

        Assert.Equal((3, 2), scene.Shown);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void A_click_that_switched_to_an_open_window_opened_nothing(bool wasInFrontBefore, int left)
    {
        // The window in front before gets the focus back when Start closes, which is no switch.
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Open(8, Other("Editor"), Left);
        scene.Open(9, Other("Player"), Left);
        scene.Foreground = W(wasInFrontBefore ? 9 : 8);
        scene.Pass(0, ReconcileMode.Enforce);

        scene.Press(20);
        scene.Restore.NoteForeground(W(9), scene.At(20.1));
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);
        scene.Pass(22);

        Assert.Equal((left, 2), scene.Shown);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void A_press_that_switched_stays_used_while_it_is_held(bool pressedAgain, int left)
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Open(8, Other("Editor"), Left);
        scene.Open(9, Other("Player"), Left);
        scene.Foreground = W(8);
        scene.Pass(0, ReconcileMode.Enforce);

        scene.Press(20);
        scene.Restore.NoteForeground(W(9), scene.At(20.02));
        scene.Hold(20.03);
        scene.Hold(20.06);
        if (pressedAgain)
        {
            scene.Press(21);
        }

        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);
        scene.Pass(22);

        Assert.Equal((left, 2), scene.Shown);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public void A_click_on_the_overview_button_opened_no_app(bool onOverviewButton, int left)
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(20);
        if (onOverviewButton)
        {
            scene.Restore.NotePressWasForOverview();
            scene.Hold(20.03);
        }

        scene.Open(1, Chrome("Inbox"), Left); // Windows opens it again, a moment later.
        scene.Foreground = W(1);
        scene.Pass(22);

        Assert.Equal((left, 2), scene.Shown);
    }

    [Fact]
    public void A_press_held_long_still_switches_when_it_is_released()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Open(8, Other("Editor"), Left);
        scene.Open(9, Other("Player"), Left);
        scene.Foreground = W(8);
        scene.Pass(0, ReconcileMode.Enforce);

        scene.Press(20);
        scene.Hold(21.5);
        scene.Restore.NoteForeground(W(9), scene.At(21.6));
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);
        scene.Pass(22);

        Assert.Equal((1, 2), scene.Shown);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public void A_press_that_opened_an_app_stays_used_while_it_is_held(bool pressedAgain, int right)
    {
        var scene = new Scene([On(3, Chrome("Inbox")), On(4, Other("Editor"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(20);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(20.02); // Not in front yet.
        scene.Hold(20.03);
        scene.Foreground = W(1);
        scene.Pass(20.05);
        Assert.Equal((3, 2), scene.Shown);

        scene.Hold(20.06);
        if (pressedAgain)
        {
            scene.Press(21);
        }

        scene.Open(2, Other("Editor"), Right);
        scene.Foreground = W(2);
        scene.Pass(22);

        Assert.Equal((3, right), scene.Shown);
    }

    [Fact]
    public void A_window_opened_by_a_press_still_held_was_not_chosen_by_it()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(20);
        scene.Open(1, Chrome("New Tab"), Left);
        scene.Pass(20.02);
        scene.Hold(20.06);
        scene.Restore.NoteForeground(W(1), scene.At(20.07));

        scene.Rename(1, "News");
        scene.Pass(21);

        Assert.Equal(3, scene.DesktopOf(1));
    }

    [Fact]
    public void An_app_with_a_window_on_a_shown_desktop_is_not_followed()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Open(2, Chrome("News"), Left);
        scene.Foreground = W(2);

        scene.Pass(300);

        Assert.Equal((1, 2), scene.Shown);
    }

    [Fact]
    public void It_waits_a_moment_for_the_window_that_belongs_on_screen()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("News"), Left);
        scene.Foreground = W(1);
        scene.Pass(300);
        Assert.True(scene.Restore.IsWaiting(scene.At(300)));
        scene.Open(2, Chrome("Inbox"), Left);

        scene.Pass(301);
        scene.Pass(303);

        Assert.Equal((1, 2), scene.Shown);
        Assert.False(scene.Restore.IsWaiting(scene.At(303)));
    }

    [Fact]
    public void If_that_window_does_not_come_the_app_is_followed_after_all()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("News"), Left);
        scene.Foreground = W(1);
        scene.Pass(300);
        Assert.Equal((1, 2), scene.Shown);
        scene.Foreground = null; // It was hidden.

        var changes = scene.Pass(302);

        Assert.Equal((3, 2), scene.Shown);
        Assert.Contains(W(1), changes.Show);
    }

    [Fact]
    public void A_switch_by_the_user_meanwhile_cancels_that()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("News"), Left);
        scene.Foreground = W(1);
        scene.Pass(300);

        scene.Restore.NoteUserSwitched();
        scene.Pass(303);

        Assert.Equal((1, 2), scene.Shown);
    }

    [Fact]
    public void Windows_open_at_start_are_never_followed()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Press(0);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Foreground = W(1);

        scene.Pass(0, ReconcileMode.Enforce);
        scene.Pass(1);

        Assert.Equal((1, 2), scene.Shown);
    }

    // ---------------------------------------------------------------- loading windows that show themselves

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_restored_window_that_shows_itself_while_loading_is_hidden_again_until_the_user_asks(bool broughtForward)
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(1);

        scene.ShowsItself(1);
        Assert.Equal([W(1)], scene.Pass(4).Hide);
        Assert.Equal((1, 2), scene.Shown);

        scene.PressInApp(4.5);
        scene.ShowsItself(1);
        Assert.Equal([W(1)], scene.Pass(4.6).Hide); // Working in another app asks for nothing.

        scene.Press(5);
        if (broughtForward)
        {
            scene.Restore.NoteForeground(W(1), scene.At(5.1)); // The taskbar button a Store app keeps while hidden.
        }

        scene.ShowsItself(1);
        scene.Pass(6);
        Assert.Equal((3, 2), scene.Shown); // Asked for, as any hidden window that shows itself (design §5.4).
    }

    [Fact]
    public void Ten_seconds_after_it_opened_it_is_followed_as_any_window()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(0, ReconcileMode.Enforce);

        scene.ShowsItself(1);
        scene.Pass(10);

        Assert.Equal((3, 2), scene.Shown);
    }

    // ---------------------------------------------------------------- the user acts

    [Fact]
    public void A_window_the_user_dragged_to_another_monitor_stays_there()
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, Chrome("New Tab"), Left);
        scene.Pass(1);

        scene.Drag(1, Right);
        scene.Pass(2);
        scene.Rename(1, "News");
        scene.Pass(3);

        Assert.Equal(2, scene.DesktopOf(1));
    }

    [Theory]
    [InlineData("on it", 1)]
    [InlineData("on its taskbar button", 1)]
    [InlineData("somewhere else", 3)]
    [InlineData("only to open it", 3)]
    [InlineData("its app brings it to the front", 3)]
    public void A_window_the_user_clicked_stays_but_the_click_that_opened_it_does_not_count(string click, int desktop)
    {
        var scene = new Scene([On(1, Chrome("Inbox")), On(3, Chrome("News"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Press(0.9);
        scene.Open(1, Chrome("New Tab"), Left);
        scene.Pass(1);
        scene.Restore.NoteForeground(W(1), scene.At(1.1));

        switch (click)
        {
            case "on it":
                scene.PressInApp(2, on: 1);
                break;
            case "on its taskbar button":
                scene.Press(2);
                scene.Restore.NoteForeground(W(1), scene.At(2.1));
                break;
            case "somewhere else":
                scene.Press(2);
                break;
            case "its app brings it to the front":
                scene.Restore.NoteForeground(W(1), scene.At(2.1));
                break;
        }

        scene.Rename(1, "News");
        scene.Pass(3);

        Assert.Equal(desktop, scene.DesktopOf(1));
    }

    [Fact]
    public void Presses_matter_during_the_period_and_while_a_window_is_new()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);

        Assert.True(scene.Restore.WantsPresses(scene.At(119)));
        Assert.False(scene.Restore.WantsPresses(scene.At(120)));

        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(300);
        Assert.True(scene.Restore.WantsPresses(scene.At(309)));
        Assert.False(scene.Restore.WantsPresses(scene.At(310)));
    }

    [Fact]
    public void Saved_windows_of_a_removed_desktop_come_back_where_its_windows_went()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        var removed = scene.Pool.GetDesktops()[2].Id;
        scene.Pool.RemoveDesktop(3, Right);
        scene.Restore.NoteDesktopRemoved(removed, scene.Pool.GetShownDesktop(Right));

        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(1);

        Assert.Equal(2, scene.DesktopOf(1));
    }

    // ---------------------------------------------------------------- saving and reporting

    [Fact]
    public void A_layout_saved_in_the_middle_keeps_what_has_not_come_back()
    {
        var scene = new Scene([On(3, Chrome("Inbox")), On(4, Other("Editor")), Pinned(Other("Player"))]);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(0, ReconcileMode.Enforce);

        var saved = scene.Restore.KeepUnused(scene.Pool.ToSnapshot());

        Assert.Equal(2, saved.Windows.Count);
        Assert.Equal("Editor", saved.Windows[1].Fingerprint?.Title);
        Assert.Equal("Player", Assert.Single(saved.Pinned!).Fingerprint?.Title);
    }

    [Fact]
    public void It_is_reported_once_when_the_period_ends_and_again_only_if_more_came_back_later()
    {
        var scene = new Scene([On(3, Chrome("Inbox")), On(4, Other("Editor"))]);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(0, ReconcileMode.Enforce);
        Assert.Null(scene.Restore.TakeReport(scene.At(119)));

        scene.Pass(120);
        Assert.Equal("Restored 1 of 2 windows (1 by title, 0 by app only); not seen: Editor.", scene.Restore.TakeReport(scene.At(120))?.Describe(0));
        Assert.Null(scene.Restore.TakeReport(scene.At(125)));

        scene.Open(2, Other("Editor"), Left);
        scene.Pass(400);
        Assert.Null(scene.Restore.TakeReport(scene.At(400)));
        scene.Pass(420);
        Assert.True(scene.Restore.IsFinished);
        Assert.Equal("Restored 2 of 2 windows (2 by title, 0 by app only).", scene.Restore.TakeReport(scene.At(420))?.Describe(0));
    }

    [Fact]
    public void It_counts_the_windows_that_wait_for_a_monitor()
    {
        var scene = new Scene([On(3, Chrome("Inbox", Third))], lastMonitorOf3: Third);
        scene.Open(1, Chrome("Inbox"), Left);
        scene.Pass(0, ReconcileMode.Enforce);

        Assert.Equal(1, scene.Restore.CountWaitingForMonitor(scene.Pool));
        Assert.EndsWith("; 1 hidden until their monitor is connected.", scene.Restore.Summarize().Describe(1), StringComparison.Ordinal);
    }

    [Fact]
    public void A_Store_app_not_known_yet_is_looked_at_again_soon()
    {
        var scene = new Scene([On(3, Chrome("Inbox"))]);
        scene.Pass(0, ReconcileMode.Enforce);
        scene.Open(1, new(@"C:\Windows\System32\ApplicationFrameHost.exe", null, "ApplicationFrameWindow", null), Left, appKnown: false);

        scene.Pass(1);

        Assert.True(scene.Restore.IsWaiting(scene.At(1)));
        Assert.False(scene.Restore.IsWaiting(scene.At(6)));
    }

    // ---------------------------------------------------------------- fixtures

    private static WindowFingerprint Chrome(string title, MonitorId? monitor = null) =>
        new(ChromePath, ChromePath, "Chrome_WidgetWin_1", title, monitor, monitor is null ? null : new WindowPlacement(SavedBounds, WindowShowState.Normal));

    private static WindowFingerprint Other(string title) => new($@"C:\Apps\{title}.exe", null, "Main", title);

    private static (int Desktop, WindowFingerprint Fingerprint) On(int desktop, WindowFingerprint fingerprint) => (desktop, fingerprint);

    private static (int Desktop, WindowFingerprint Fingerprint) Pinned(WindowFingerprint fingerprint) => (0, fingerprint);

    /// <summary>A PC after a reboot: the pool restored from the saved layout, and windows that do what they are told.</summary>
    private sealed class Scene
    {
        private readonly TimeSpan _start = TimeSpan.FromSeconds(40); // Since boot.
        private readonly Dictionary<WindowId, (WindowFingerprint Fingerprint, bool IsAppKnown, MonitorId Monitor, bool IsVisible)> _windows = [];

        public Scene((int Desktop, WindowFingerprint Fingerprint)[] places, MonitorId? lastMonitorOf3 = null)
        {
            var ids = Enumerable.Range(1, 6).Select(n => new DesktopId(new Guid(n, 0, 0, new byte[8]))).ToList();
            var windows = places.Select((p, i) => (Id: W(101 + i), p.Desktop, p.Fingerprint)).ToList();
            Saved = new PoolSnapshot(
                [.. ids.Select((d, i) => new DesktopSnapshot(d, null, i == 2 ? lastMonitorOf3 : null))],
                [new MonitorAssignment(Left, ids[0]), new MonitorAssignment(Right, ids[1])],
                [.. windows.Where(w => w.Desktop > 0).Select(w => new WindowAssignment(w.Id, ids[w.Desktop - 1], w.Fingerprint))],
                [.. windows.Where(w => w.Desktop == 0).Select(w => new PinnedWindow(w.Id, w.Fingerprint))],
                Yesterday);
            Pool = DesktopPool.Restore(Saved, [Left, Right]);
            Restore = LayoutRestore.Start(Saved, Today, DeskswapSettings.Default, _start)!;
        }

        public PoolSnapshot Saved { get; }

        public DesktopPool Pool { get; }

        public LayoutRestore Restore { get; }

        public WindowId? Foreground { get; set; }

        public (int Left, int Right) Shown => (Pool.GetShownNumber(Left), Pool.GetShownNumber(Right));

        public TimeSpan At(double seconds) => _start + TimeSpan.FromSeconds(seconds);

        public int DesktopOf(int n) => NumberOf(Pool, W(n));

        public (MonitorId Monitor, bool IsVisible) Where(int n) => (_windows[W(n)].Monitor, _windows[W(n)].IsVisible);

        public void Open(int n, WindowFingerprint fingerprint, MonitorId on, bool appKnown = true) => _windows[W(n)] = (fingerprint, appKnown, on, true);

        public void Rename(int n, string title) =>
            _windows[W(n)] = _windows[W(n)] with { Fingerprint = _windows[W(n)].Fingerprint with { Title = title } };

        public void Drag(int n, MonitorId to) => _windows[W(n)] = _windows[W(n)] with { Monitor = to };

        public void ShowsItself(int n) => _windows[W(n)] = _windows[W(n)] with { IsVisible = true };

        /// <summary>A click on the taskbar.</summary>
        public void Press(double seconds) => Restore.NotePress(null, TaskbarClick, isHeld: false, At(seconds));

        /// <summary>That click, still held.</summary>
        public void Hold(double seconds) => Restore.NotePress(null, TaskbarClick, isHeld: true, At(seconds));

        /// <summary>A click or Enter in an app: on one of the windows, or another.</summary>
        public void PressInApp(double seconds, int? on = null) => Restore.NotePress(on is { } n ? W(n) : null, null, isHeld: false, At(seconds));

        /// <summary>The app followed in one step, without applying it.</summary>
        public RestoreLaunch? Launch(double seconds) => Restore.Next(
            [.. _windows.Select(w => new ObservedWindow(w.Key, w.Value.Monitor, w.Value.IsVisible))],
            w => (_windows[w].Fingerprint, _windows[w].IsAppKnown),
            Pool,
            ReconcileMode.FollowActivation,
            Foreground,
            At(seconds)).Launch;

        /// <summary>One reconcile, as the app does it, with its changes applied to the windows.</summary>
        public PoolChanges Pass(double seconds, ReconcileMode mode = ReconcileMode.FollowActivation)
        {
            var now = At(seconds);
            List<ObservedWindow> observed = [.. _windows.Select(w => new ObservedWindow(w.Key, w.Value.Monitor, w.Value.IsVisible))];
            var step = Restore.Next(observed, w => (_windows[w].Fingerprint, _windows[w].IsAppKnown), Pool, mode, Foreground, now);
            var changes = Pool.Reconcile(observed, mode, Foreground, Restore.NotToFollow(now), step);
            foreach (var window in changes.Hide)
            {
                _windows[window] = _windows[window] with { IsVisible = false };
            }

            foreach (var relocation in changes.Relocations)
            {
                _windows[relocation.Window] = _windows[relocation.Window] with { Monitor = relocation.To };
            }

            foreach (var window in changes.Show)
            {
                _windows[window] = _windows[window] with { IsVisible = true };
            }

            AssertInvariants(Pool);
            foreach (var (id, window) in _windows)
            {
                Assert.Equal(Pool.IsPinned(id) || Pool.ShouldBeVisible(id), window.IsVisible);
                Assert.True(Pool.IsPinned(id) || !window.IsVisible || !Pool.TryGetDesktopOf(id, out var d) || Pool.GetMonitorShowing(d) == window.Monitor);
            }

            return changes;
        }
    }
}

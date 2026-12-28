using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §5.3 and m4-plan §2.1: recognizing the saved windows as their apps open them again after a reboot.</summary>
public class RestoreMatcherTests
{
    private const string ChromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string ChromeClass = "Chrome_WidgetWin_1";
    private const string NotepadId = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";
    private const string FrameHost = @"C:\Windows\System32\ApplicationFrameHost.exe";

    private static readonly DesktopId[] D = [.. Enumerable.Range(1, 6).Select(n => new DesktopId(new Guid(n, 0, 0, new byte[8])))];
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(40); // Since boot.
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(2);

    // ---------------------------------------------------------------- titles that settle

    [Fact]
    public void Two_Chrome_windows_trade_entries_as_their_titles_settle()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")));
        restore.Open(1, Chrome("New Tab - Google Chrome"));
        restore.Open(2, Chrome("New Tab - Google Chrome"));
        restore.Update(1);
        Assert.Equal((3, 4), (restore.DesktopOf(1), restore.DesktopOf(2)));

        restore.Rename(1, "News - Google Chrome");
        var changes = restore.Update(3);

        Assert.Equal((4, 3), (restore.DesktopOf(1), restore.DesktopOf(2)));
        Assert.Equal([W(1), W(2)], changes.Select(c => c.Window));
        restore.Rename(2, "Inbox - Google Chrome");
        Assert.Empty(restore.Update(4));
    }

    [Fact]
    public void A_title_that_changed_a_little_is_matched_by_its_words()
    {
        var restore = new Restore(On(2, Chrome("Inbox - Gmail - Google Chrome")), On(3, Chrome("Deskswap issues - GitHub - Google Chrome")));
        restore.Open(1, Chrome("Deskswap pull requests - GitHub - Google Chrome"));
        restore.Open(2, Chrome("(3) Inbox - Gmail - Google Chrome"));

        restore.Update(1);

        Assert.Equal((3, 2), (restore.DesktopOf(1), restore.DesktopOf(2)));
    }

    [Fact]
    public void Words_every_title_shares_do_not_count()
    {
        var restore = new Restore(On(2, Chrome("Inbox - Google Chrome")), On(3, Chrome("News of the day - Google Chrome")));
        restore.Open(1, Chrome("Google Chrome")); // Nothing of its own: the first entry in order, not the shortest title.

        restore.Update(1);

        Assert.Equal(2, restore.DesktopOf(1));
        Assert.Equal((0, 1), (restore.Matcher.Summarize().ByTitle, restore.Matcher.Summarize().ByAppOnly));
    }

    [Fact]
    public void A_window_titled_like_a_saved_new_tab_still_trades_when_its_page_loads()
    {
        var restore = new Restore(On(2, Chrome("New Tab - Google Chrome")), On(3, Chrome("Inbox - Google Chrome")));
        restore.Open(1, Chrome("New Tab - Google Chrome"));
        restore.Update(1);
        Assert.Equal(2, restore.DesktopOf(1));

        restore.Rename(1, "Inbox - Google Chrome");
        restore.Update(2);

        Assert.Equal(3, restore.DesktopOf(1));
    }

    [Fact]
    public void After_10_seconds_a_match_is_final()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")));
        restore.Open(1, Chrome("New Tab - Google Chrome"));
        restore.Update(1);

        restore.Rename(1, "News - Google Chrome");

        Assert.Empty(restore.Update(11));
        Assert.Equal(3, restore.DesktopOf(1));
    }

    [Fact]
    public void Just_before_10_seconds_it_still_trades()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")));
        restore.Open(1, Chrome("New Tab - Google Chrome"));
        restore.Update(1);

        restore.Rename(1, "News - Google Chrome");
        restore.Update(10.9);

        Assert.Equal(4, restore.DesktopOf(1));
    }

    [Fact]
    public void Two_Notepad_windows_find_their_files()
    {
        var restore = new Restore(On(2, Notepad("budget.txt - Notepad")), On(3, Notepad("ideas.txt - Notepad")));
        restore.Open(1, Notepad("*ideas.txt - Notepad"));
        restore.Open(2, Notepad("budget.txt - Notepad"));

        restore.Update(0);

        Assert.Equal((3, 2), (restore.DesktopOf(1), restore.DesktopOf(2)));
    }

    // ---------------------------------------------------------------- the user acts

    [Fact]
    public void A_window_the_user_acted_on_does_not_trade()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")));
        restore.Open(1, Chrome("New Tab - Google Chrome"));
        restore.Update(1);

        restore.Matcher.NoteUserAction(W(1));
        restore.Rename(1, "News - Google Chrome");
        restore.Open(2, Chrome("Inbox - Google Chrome"));
        restore.Update(2);

        Assert.Equal((3, 4), (restore.DesktopOf(1), restore.DesktopOf(2))); // The other window can't have its entry.
    }

    [Fact]
    public void A_window_the_user_moved_before_it_was_seen_is_not_matched()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")));
        restore.Matcher.NoteUserAction(W(1));
        restore.Open(1, Chrome("Inbox - Google Chrome"));

        Assert.Empty(restore.Update(1));
        Assert.Single(restore.Matcher.Unused);
    }

    // ---------------------------------------------------------------- which app

    [Fact]
    public void Chrome_profiles_do_not_take_each_others_entries()
    {
        var restore = new Restore(On(2, Chrome("Inbox - Google Chrome")), On(3, Chrome("Inbox - Google Chrome", "Chrome.UserData.Profile1")));
        restore.Open(1, Chrome("Inbox - Google Chrome", "Chrome.UserData.Profile1"));
        restore.Open(2, Chrome("Other - Google Chrome", "Chrome.UserData.Profile2"));

        restore.Update(1);

        Assert.Equal(3, restore.DesktopOf(1));
        Assert.Null(restore.DesktopOf(2));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\slack\app-4.41.98\slack.exe", @"C:\Users\me\AppData\Local\slack\app-4.41.105\slack.exe")]
    [InlineData(@"C:\Users\me\AppData\Local\Discord\app-1.0.9163\Discord.exe", @"c:\users\me\AppData\Local\Discord\app-1.0.9170\discord.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Name_1.2.3.0_x64__abc\app\x.exe", @"C:\Program Files\WindowsApps\Name_1.3.0.0_x64__abc\app\x.exe")]
    [InlineData(@"C:\Apps\tool\2.0.0-beta3\tool.exe", @"C:\Apps\tool\2.0.0\tool.exe")]
    public void An_app_that_updated_into_another_versioned_folder_still_matches(string before, string after)
    {
        // Slack's app id can't be read, so it is the path; one that couldn't be read at all falls back to the path too.
        foreach (string? id in new[] { "path", null })
        {
            var restore = new Restore(On(4, new(id is null ? null : before, before, ChromeClass, "general - Slack")));
            restore.Open(1, new(id is null ? null : after, after, ChromeClass, "random - Slack"));

            restore.Update(1);

            Assert.Equal(4, restore.DesktopOf(1));
        }
    }

    [Theory]
    [InlineData(@"C:\Apps\one\app.exe", @"C:\Apps\two\app.exe")]
    [InlineData(@"C:\Apps\one-1.0\app.exe", @"C:\Apps\two-1.1\app.exe")]
    [InlineData(@"C:\Apps\app-1.0.1\app.exe", @"C:\Apps\app-1.0.2\updater.exe")]
    [InlineData(@"C:\Apps\app-1.0.1\tool1.2.exe", @"C:\Apps\app-1.0.1\tool1.3.exe")]
    public void Another_folder_or_file_is_another_app(string before, string after)
    {
        var restore = new Restore(On(4, new(before, before, "Main", "Same")));
        restore.Open(1, new(after, after, "Main", "Same"));

        Assert.Empty(restore.Update(1));
    }

    [Fact]
    public void With_two_versions_side_by_side_the_same_version_is_preferred()
    {
        static WindowFingerprint Python(string version) => new(null, $@"C:\Python\{version}\pythonw.exe", "Tk", "tk");
        var restore = new Restore(On(2, Python("3.12.1")), On(3, Python("3.13.0")));
        restore.Open(1, Python("3.13.0"));

        restore.Update(1);

        Assert.Equal(3, restore.DesktopOf(1));
    }

    // ---------------------------------------------------------------- Store apps

    [Fact]
    public void A_Store_app_is_matched_once_its_app_is_known()
    {
        var restore = new Restore(On(4, Store("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calculator")));
        restore.Open(1, Store(FrameHost, "Calculator"), appKnown: false);
        Assert.Empty(restore.Update(1));

        restore.Open(1, Store("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calculator"));
        restore.Update(1.5);

        Assert.Equal(4, restore.DesktopOf(1));
    }

    [Fact]
    public void A_frame_whose_app_stays_unknown_matches_only_the_same_title()
    {
        // Saved before their apps were known, so both have the frame host's id, which every Store app shares.
        var restore = new Restore(On(3, Store(FrameHost, "Calculator")), On(4, Store(FrameHost, "Settings")));
        restore.Open(1, Store(FrameHost, "Settings"), appKnown: false);
        restore.Open(2, Store(FrameHost, "Clock"), appKnown: false);

        Assert.Empty(restore.Update(1));
        Assert.Empty(restore.Update(2.9));
        restore.Update(3);

        Assert.Equal(4, restore.DesktopOf(1));
        Assert.Null(restore.DesktopOf(2));
    }

    [Fact]
    public void A_window_that_turns_out_to_be_another_apps_gives_its_entry_back()
    {
        var restore = new Restore(On(2, Chrome("Inbox - Google Chrome")), On(3, Chrome("Docs", "Chrome.App1")));
        restore.Open(1, Chrome("Docs"));
        restore.Update(1);
        Assert.Equal(2, restore.DesktopOf(1));

        restore.Open(1, Chrome("Docs", "Chrome.App1"));
        restore.Update(2);

        Assert.Equal(3, restore.DesktopOf(1));
        Assert.Equal(D[1], Assert.Single(restore.Matcher.Unused).Desktop);
    }

    // ---------------------------------------------------------------- classes

    [Fact]
    public void A_WinForms_window_matches_whatever_its_process_added_to_its_class()
    {
        const string Path = @"C:\Apps\Ledger.exe";
        var restore = new Restore(On(3, new(Path, Path, WindowClasses.Normalize("WindowsForms10.Window.8.app.0.141b42a_r6_ad1"), "Ledger")));
        restore.Open(1, new(Path, Path, WindowClasses.Normalize("WindowsForms10.Window.8.app.0.33c0d9d_r9_ad1"), "Ledger"));

        restore.Update(1);

        Assert.Equal(3, restore.DesktopOf(1));
    }

    [Fact]
    public void Telegram_matches_after_updating_its_Qt_even_with_the_class_saved_whole()
    {
        const string Path = @"C:\Users\me\AppData\Roaming\Telegram Desktop\Telegram.exe";
        var restore = new Restore(On(3, new(Path, Path, "Qt51517QWindowIcon", "Telegram (2)")));
        restore.Open(1, new(Path, Path, WindowClasses.Normalize("Qt660QWindowIcon"), "Telegram"));

        restore.Update(1);

        Assert.Equal(3, restore.DesktopOf(1));
    }

    [Fact]
    public void A_window_of_a_class_no_saved_window_had_is_not_matched()
    {
        var restore = new Restore(On(3, new("App", null, "Main", "Project")));
        restore.Open(1, new("App", null, "Splash", "Project"));

        Assert.Empty(restore.Update(1));
    }

    [Fact]
    public void Among_an_apps_classes_the_same_one_is_preferred_but_not_required()
    {
        var restore = new Restore(On(2, new("App", null, "Main", "One")), On(3, new("App", null, "Tool", "Two")));
        restore.Open(1, new("App", null, "Tool", "x"));
        restore.Update(1);
        Assert.Equal(3, restore.DesktopOf(1));

        restore.Open(2, new("App", null, "Tool", "y"));
        restore.Update(2);
        Assert.Equal(2, restore.DesktopOf(2));
    }

    // ---------------------------------------------------------------- one to one

    [Fact]
    public void With_more_windows_than_entries_the_best_ones_match_and_the_rest_get_nothing()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")));
        restore.Open(1, Chrome("New Tab - Google Chrome"));
        restore.Update(1);
        Assert.Equal(3, restore.DesktopOf(1));

        restore.Open(2, Chrome("Inbox - Google Chrome"));
        var changes = restore.Update(2);

        Assert.Equal(3, restore.DesktopOf(2));
        Assert.Contains(new RestoreMatch(W(1), null), changes); // Told to go back where it opened.
    }

    [Fact]
    public void With_more_entries_than_windows_the_rest_wait_and_expire_with_the_period()
    {
        var restore = new Restore(On(2, Notepad("a.txt - Notepad")), On(3, Notepad("b.txt - Notepad")), On(4, Notepad("c.txt - Notepad")));
        restore.Open(1, Notepad("b.txt - Notepad"));
        restore.Update(1);
        Assert.Equal([D[1], D[3]], restore.Matcher.Unused.Select(e => e.Desktop!.Value));

        restore.Update(120);

        Assert.Empty(restore.Matcher.Unused);
        Assert.True(restore.Matcher.IsFinished);
        var summary = restore.Matcher.Summarize();
        Assert.Equal((1, 3, 1, 0), (summary.Restored, summary.Total, summary.ByTitle, summary.ByAppOnly));
        Assert.Equal(["a.txt - Notepad", "c.txt - Notepad"], summary.NotSeen.Select(e => e.Fingerprint.Title));
    }

    [Fact]
    public void A_splash_screen_gives_its_entry_back_when_it_closes()
    {
        var restore = new Restore(On(3, new("Discord", null, ChromeClass, "general - Discord")));
        restore.Open(1, new("Discord", null, ChromeClass, "Discord Updater"));
        restore.Update(1);
        Assert.Equal(3, restore.DesktopOf(1));

        restore.Close(1);
        restore.Open(2, new("Discord", null, ChromeClass, "Discord"));
        restore.Update(20);

        Assert.Equal(3, restore.DesktopOf(2));
    }

    [Fact]
    public void A_window_the_user_acted_on_and_closed_does_not_give_its_entry_back()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")));
        restore.Open(1, Chrome("Inbox - Google Chrome"));
        restore.Update(1);
        restore.Matcher.NoteUserAction(W(1));

        restore.Close(1);
        restore.Open(2, Chrome("New Tab - Google Chrome"));
        restore.Update(2);

        Assert.Null(restore.DesktopOf(2));
        Assert.Empty(restore.Matcher.Unused);
    }

    // ---------------------------------------------------------------- ties

    [Fact]
    public void Identical_titles_go_to_the_shown_desktops_first_then_by_number_then_pinned()
    {
        // Saved in another order; the monitors showed desktops 5 and 4.
        var saved = Saved([Pinned(Chrome("Same")), On(6, Chrome("Same")), On(2, Chrome("Same")), On(4, Chrome("Same")), On(5, Chrome("Same"))], shown: [5, 4]);
        var restore = new Restore(saved);
        for (int n = 1; n <= 5; n++)
        {
            restore.Open(n, Chrome("Same"));
        }

        restore.Update(1);

        Assert.Equal([5, 4, 2, 6, 0], Enumerable.Range(1, 5).Select(restore.DesktopOf));
    }

    [Fact]
    public void Identical_titles_never_trade()
    {
        var restore = new Restore(On(2, Chrome("Same")), On(3, Chrome("Same")));
        restore.Open(2, Chrome("Same"));
        restore.Update(1);
        restore.Open(1, Chrome("Same"));
        restore.Update(2);

        restore.Rename(2, "Else"); // Fits both entries as badly as each other.
        restore.Update(3);
        restore.Rename(2, "Same");
        restore.Update(4);

        Assert.Equal((3, 2), (restore.DesktopOf(1), restore.DesktopOf(2)));
    }

    // ---------------------------------------------------------------- periods

    [Fact]
    public void Nothing_matches_after_the_period_for_an_app_that_was_open()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")));
        restore.Open(1, Chrome("Inbox - Google Chrome"));
        restore.Update(1);

        restore.Open(2, Chrome("News - Google Chrome"));

        Assert.Empty(restore.Update(120));
        Assert.Null(restore.DesktopOf(2));
    }

    [Fact]
    public void A_match_does_not_trade_once_its_apps_period_ended()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")), On(5, Chrome("Docs - Google Chrome")));
        restore.Open(1, Chrome("Docs - Google Chrome"));
        restore.Update(1);
        restore.Open(2, Chrome("New Tab - Google Chrome"));
        restore.Update(119);

        restore.Rename(2, "News - Google Chrome");

        Assert.Empty(restore.Update(121));
        Assert.Equal(3, restore.DesktopOf(2));
    }

    [Fact]
    public void An_app_first_opened_later_is_matched_for_15_seconds()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")), On(5, Chrome("Docs - Google Chrome")));
        restore.Update(120);
        Assert.Equal(3, restore.Matcher.Unused.Count);

        restore.Open(1, Chrome("News - Google Chrome"));
        restore.Update(300);
        restore.Open(2, Chrome("Inbox - Google Chrome"));
        restore.Update(314);
        restore.Open(3, Chrome("Docs - Google Chrome"));
        restore.Update(315);

        Assert.Equal((4, 3, (int?)null), (restore.DesktopOf(1), restore.DesktopOf(2), restore.DesktopOf(3)));
        Assert.True(restore.Matcher.IsFinished);
    }

    [Fact]
    public void A_second_launch_is_not_matched()
    {
        var restore = new Restore(On(3, Chrome("Inbox - Google Chrome")), On(4, Chrome("News - Google Chrome")));
        restore.Open(1, Chrome("Inbox - Google Chrome"));
        restore.Update(300);
        restore.Close(1);
        restore.Update(400);

        restore.Open(2, Chrome("News - Google Chrome"));

        Assert.Empty(restore.Update(500));
    }

    [Fact]
    public void The_first_launch_counts_until_30_minutes()
    {
        var restore = new Restore(On(3, Chrome("Inbox")), On(4, Notepad("a.txt")));
        restore.Open(1, Chrome("Inbox"));
        restore.Update((30 * 60) - 1);
        restore.Open(2, Notepad("a.txt"));
        restore.Update(30 * 60);

        Assert.Equal(3, restore.DesktopOf(1));
        Assert.Null(restore.DesktopOf(2));
        Assert.Empty(restore.Matcher.Unused);
        Assert.False(restore.Matcher.IsFinished); // Chrome has its 15 s.

        restore.Update((30 * 60) + 14);
        Assert.True(restore.Matcher.IsFinished);
    }

    [Fact]
    public void An_app_opened_as_the_period_ends_still_gets_its_15_seconds()
    {
        var restore = new Restore(On(3, Chrome("Inbox")), On(4, Chrome("News")));
        restore.Open(1, Chrome("Inbox"));
        restore.Update(118);
        restore.Open(2, Chrome("News"));
        restore.Update(125);

        Assert.Equal(4, restore.DesktopOf(2));
    }

    [Fact]
    public void While_suspended_time_counts_but_nothing_expires_until_the_next_update()
    {
        var restore = new Restore(On(2, Chrome("Inbox")), On(3, Chrome("News")), On(4, Notepad("a.txt")));
        restore.Open(1, Chrome("Inbox"));
        restore.Update(5);

        // Paused from here to minute 5: no updates. A layout saved meanwhile keeps every unused entry.
        Assert.Equal(2, restore.Matcher.KeepUnused(EmptyLayout()).Windows.Count);

        restore.Rename(1, "News"); // Its 10 s went by.
        restore.Open(2, Chrome("News")); // Chrome was open before, and the restore period went by.
        restore.Open(3, Notepad("a.txt")); // Opened during the pause: its first launch.
        restore.Update(300);

        Assert.Equal((2, null, 4), (restore.DesktopOf(1), restore.DesktopOf(2), restore.DesktopOf(3)));
    }

    // ---------------------------------------------------------------- pins, saving and a second reboot

    [Fact]
    public void A_pinned_window_comes_back_pinned_on_its_monitor()
    {
        var restore = new Restore(Pinned(Notepad("Terminal") with { Monitor = Right }), On(2, Notepad("a.txt")));
        restore.Open(1, Notepad("Terminal"));

        var match = Assert.Single(restore.Update(1));

        Assert.True(match.Entry!.IsPinned);
        Assert.Equal(Right, match.Entry.Fingerprint.Monitor);
    }

    [Fact]
    public void Unused_entries_survive_a_second_reboot_in_the_middle_of_the_restore()
    {
        var restore = new Restore(On(2, Chrome("Inbox")), On(3, Chrome("News")), On(4, Notepad("a.txt")), Pinned(Notepad("pinned.txt")));
        restore.Open(1, Chrome("News"));
        restore.Update(1);
        var live = EmptyLayout() with { Windows = [new WindowAssignment(W(1), D[2], Chrome("News"))] };

        var saved = LayoutFormat.Read(LayoutFormat.Write(restore.Matcher.KeepUnused(live)))!;
        var again = new Restore(saved);
        again.Open(11, Notepad("pinned.txt"));
        again.Open(12, Notepad("a.txt"));
        again.Open(13, Chrome("Inbox"));
        again.Open(14, Chrome("News"));
        again.Update(1);

        Assert.Equal([0, 4, 2, 3], Enumerable.Range(11, 4).Select(again.DesktopOf));
        Assert.Same(live, again.Matcher.KeepUnused(live)); // All used: nothing to add.
    }

    [Fact]
    public void A_layout_that_still_has_the_saved_windows_does_not_get_them_twice()
    {
        var saved = Saved([On(2, Chrome("Inbox")), Pinned(Notepad("a.txt"))]);
        var matcher = new RestoreMatcher(saved, Period, Start);

        Assert.Same(saved, matcher.KeepUnused(saved)); // Before the first pass, the restored pool lists them itself.
    }

    [Fact]
    public void Entries_of_a_removed_desktop_go_where_its_windows_went()
    {
        var restore = new Restore(On(4, Chrome("Inbox")));
        restore.Matcher.NoteDesktopRemoved(D[3], D[1]);
        var without = EmptyLayout() with { Desktops = [.. EmptyLayout().Desktops.Where(d => d.Id != D[3])] };
        Assert.Equal(D[1], Assert.Single(restore.Matcher.KeepUnused(without).Windows).Desktop);

        restore.Open(1, Chrome("Inbox"));
        restore.Update(1);

        Assert.Equal(2, restore.DesktopOf(1));
    }

    [Fact]
    public void Windows_that_can_not_be_recognized_are_left_out()
    {
        var saved = Saved([On(2, Chrome("Inbox"))]) with
        {
            Windows =
            [
                new WindowAssignment(W(90), D[1]), // A schema 1 file, or never read.
                new WindowAssignment(W(91), D[1], new WindowFingerprint(null, null, "Main", "No app")),
                new WindowAssignment(W(92), DesktopId.New(), Chrome("On a desktop that isn't saved")),
            ],
        };
        var matcher = new RestoreMatcher(saved, Period, Start);

        Assert.Empty(matcher.Unused);
        Assert.True(matcher.IsFinished);
    }

    // ---------------------------------------------------------------- a real layout

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_real_layout_comes_back_whatever_order_its_windows_arrive_in(int seed)
    {
        const string Work = "Chrome.UserData.Profile1";
        const string Telegram = @"C:\Users\me\AppData\Roaming\Telegram Desktop\Telegram.exe";
        const string SlackBefore = @"C:\Users\me\AppData\Local\slack\app-4.41.98\slack.exe";
        const string SlackNow = @"C:\Users\me\AppData\Local\slack\app-4.41.105\slack.exe";
        const string WhatsApp = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App";
        const string Notes = "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe!App";

        // Saved title and place, then the window as it opens now and the title it settles on.
        (Place Saved, WindowFingerprint Opens, string Settles)[] windows =
        [
            (On(1, Chrome("Inbox (4) - Gmail - Google Chrome")), Chrome("New Tab - Google Chrome"), "Inbox (7) - Gmail - Google Chrome"),
            (On(3, Chrome("Deskswap - GitHub - Google Chrome")), Chrome("New Tab - Google Chrome"), "Deskswap - GitHub - Google Chrome"),
            (On(4, Chrome("Board - Jira - Google Chrome", Work)), Chrome("New Tab - Google Chrome", Work), "Board - Jira - Google Chrome"),
            (On(2, Store(WhatsApp, "WhatsApp")), Store(WhatsApp, "WhatsApp"), "(2) WhatsApp"),
            (On(2, new(Telegram, Telegram, "QtQWindowIcon", "Telegram (12)")), new(Telegram, Telegram, "QtQWindowIcon", "Telegram"), "Telegram (3)"),
            (On(5, new(SlackBefore, SlackBefore, ChromeClass, "general - Slack")), new(SlackNow, SlackNow, ChromeClass, "Slack"), "random - Slack"),
            (Pinned(Store(Notes, "Sticky Notes")), Store(Notes, "Sticky Notes"), "Sticky Notes"),
            (On(6, Notepad("budget.txt - Notepad")), Notepad("Notepad"), "budget.txt - Notepad"),
            (On(3, Notepad("ideas.txt - Notepad")), Notepad("Notepad"), "*ideas.txt - Notepad"),
        ];
        var restore = new Restore(Saved([.. windows.Select(w => w.Saved)], shown: [3, 1]));

        var random = new Random(seed);
        int[] arrival = [.. Enumerable.Range(0, windows.Length)];
        random.Shuffle(arrival);
        double now = 0;
        foreach (int i in arrival)
        {
            restore.Open(i + 1, windows[i].Opens);
            restore.Update(now += random.NextDouble() / 2);
        }

        random.Shuffle(arrival);
        foreach (int i in arrival)
        {
            restore.Rename(i + 1, windows[i].Settles);
            restore.Update(now += random.NextDouble() / 2);
        }

        Assert.Equal(windows.Select(w => (int?)w.Saved.Desktop), Enumerable.Range(1, windows.Length).Select(restore.DesktopOf));
        Assert.Equal((windows.Length, 0), (restore.Matcher.Summarize().Restored, restore.Matcher.Unused.Count));
    }

    // ---------------------------------------------------------------- fixtures

    private static WindowFingerprint Chrome(string title, string appId = ChromePath) => new(appId, ChromePath, ChromeClass, title);

    private static WindowFingerprint Notepad(string title) => new(NotepadId, null, "Notepad", title);

    private static WindowFingerprint Store(string appId, string title) => new(appId, FrameHost, "ApplicationFrameWindow", title);

    private static Place On(int desktop, WindowFingerprint fingerprint) => new(desktop, fingerprint);

    private static Place Pinned(WindowFingerprint fingerprint) => new(0, fingerprint);

    private static PoolSnapshot EmptyLayout() => new([.. D.Select(d => new DesktopSnapshot(d, null, null))], [], [], []);

    /// <summary>A layout of six desktops; saved windows get ids from 101.</summary>
    private static PoolSnapshot Saved(Place[] places, int[]? shown = null)
    {
        var windows = places.Select((p, i) => (Id: W(101 + i), p.Desktop, p.Fingerprint)).ToList();
        return EmptyLayout() with
        {
            Monitors = [.. (shown ?? []).Select((n, i) => new MonitorAssignment(new MonitorId($"m{i}"), D[n - 1]))],
            Windows = [.. windows.Where(w => w.Desktop > 0).Select(w => new WindowAssignment(w.Id, D[w.Desktop - 1], w.Fingerprint))],
            Pinned = [.. windows.Where(w => w.Desktop == 0).Select(w => new PinnedWindow(w.Id, w.Fingerprint))],
        };
    }

    /// <summary>Where a window was saved: a desktop's number, or 0 for pinned.</summary>
    private sealed record Place(int Desktop, WindowFingerprint Fingerprint);

    /// <summary>A restore as the app would drive it: the open windows, and where the matcher has sent each so far.</summary>
    private sealed class Restore(PoolSnapshot saved)
    {
        private readonly Dictionary<WindowId, RestoreWindow> _open = [];
        private readonly Dictionary<WindowId, RestoreEntry?> _matches = [];

        public Restore(params Place[] places)
            : this(Saved(places))
        {
        }

        public RestoreMatcher Matcher { get; } = new(saved, Period, Start);

        public void Open(int n, WindowFingerprint fingerprint, bool appKnown = true) => _open[W(n)] = new RestoreWindow(W(n), fingerprint, appKnown);

        public void Rename(int n, string title) => _open[W(n)] = _open[W(n)] with { Fingerprint = _open[W(n)].Fingerprint with { Title = title } };

        public void Close(int n) => _open.Remove(W(n));

        public IReadOnlyList<RestoreMatch> Update(double seconds)
        {
            var changes = Matcher.Update([.. _open.Values], Start + TimeSpan.FromSeconds(seconds));
            foreach (var change in changes)
            {
                _matches[change.Window] = change.Entry;
            }

            var entries = _matches.Where(m => _open.ContainsKey(m.Key) && m.Value is not null).Select(m => m.Value!.SavedAs).ToList();
            Assert.Equal(entries.Count, entries.Distinct().Count()); // One to one, always.
            return changes;
        }

        /// <summary>The desktop a window was sent to: its number, 0 for pinned, <see langword="null"/> without a match.</summary>
        public int? DesktopOf(int n) =>
            _matches.GetValueOrDefault(W(n)) is not { } entry ? null
            : entry.Desktop is { } desktop ? Array.IndexOf(D, desktop) + 1
            : 0;
    }
}

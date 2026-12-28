using System.Text.Json;
using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>
/// Design §5.3, §10 and m4-plan §2.7: <c>layout.json</c> schema 2, with what identifies each window after a reboot, and
/// when it is written.
/// </summary>
public class LayoutSnapshotTests
{
    private const string Desktop1 = "5d392284-7bc0-4b17-9a07-41328ee65e32";
    private const string Desktop2 = "c8ab6d1d-f90f-4927-808d-bc0a6e73b98e";

    /// <summary>A schema 1 file as M3 wrote it (pinned windows as bare ids).</summary>
    private const string SchemaOne = $$"""
        {
          "schemaVersion": 1,
          "pool": {
            "desktops": [
              { "id": { "value": "{{Desktop1}}" }, "name": null, "lastMonitor": { "value": "left" } },
              { "id": { "value": "{{Desktop2}}" }, "name": "Work", "lastMonitor": { "value": "right" } }
            ],
            "monitors": [
              { "monitor": { "value": "left" }, "desktop": { "value": "{{Desktop1}}" } },
              { "monitor": { "value": "right" }, "desktop": { "value": "{{Desktop2}}" } }
            ],
            "windows": [
              { "window": { "handle": 1, "processId": 1001, "processStartTicks": 42 }, "desktop": { "value": "{{Desktop2}}" } }
            ],
            "pinned": [
              { "handle": 2, "processId": 1002, "processStartTicks": 42 }
            ]
          }
        }
        """;

    private static readonly WindowFingerprint Chrome = new(
        AppId: @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        ExePath: @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        WindowClass: "Chrome_WidgetWin_1",
        Title: "Inbox - Google Chrome",
        Monitor: Left,
        Placement: new WindowPlacement(ScreenRect.FromSize(10, 20, 800, 600), WindowShowState.Maximized));

    private static readonly WindowFingerprint Calculator = new(
        AppId: "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
        ExePath: @"C:\Windows\System32\ApplicationFrameHost.exe",
        WindowClass: "ApplicationFrameWindow",
        Title: "Calculator",
        Monitor: Right,
        Placement: new WindowPlacement(ScreenRect.FromSize(-1900, 40, 320, 500), WindowShowState.Minimized, RestoresToMaximized: true));

    private static readonly SessionStamp Session = new(
        new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 15, 8, 0, 41, TimeSpan.Zero));

    // ---------------------------------------------------------------- the file

    [Fact]
    public void A_schema_1_file_loads_with_its_windows_and_pins_and_no_fingerprints()
    {
        var snapshot = LayoutFormat.Read(SchemaOne);

        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot.Desktops.Count);
        Assert.Equal("Work", snapshot.Desktops[1].Name);
        var window = Assert.Single(snapshot.Windows);
        Assert.Equal(W(1), window.Window);
        Assert.Equal(Guid.Parse(Desktop2), window.Desktop.Value);
        Assert.Null(window.Fingerprint);
        var pinned = Assert.Single(snapshot.Pinned!);
        Assert.Equal(new PinnedWindow(W(2)), pinned);
        Assert.Null(snapshot.TakenIn);
    }

    [Fact]
    public void A_schema_1_file_restores_the_pool_as_before()
    {
        var pool = DesktopPool.Restore(LayoutFormat.Read(SchemaOne)!, [Left, Right]);

        Assert.Equal(2, NumberOf(pool, W(1)));
        Assert.True(pool.IsPinned(W(2)));
        Assert.Equal(2, pool.GetShownNumber(Right));
        AssertInvariants(pool);
    }

    [Fact]
    public void The_earliest_schema_1_file_without_pins_loads()
    {
        string withoutPins = SchemaOne.Replace("\"pinned\": [\r\n", "\"x\": [\r\n", StringComparison.Ordinal)
            .Replace("\"pinned\": [\n", "\"x\": [\n", StringComparison.Ordinal);

        var snapshot = LayoutFormat.Read(withoutPins);

        Assert.NotNull(snapshot);
        Assert.Null(snapshot.Pinned);
        Assert.Single(snapshot.Windows);
    }

    [Fact]
    public void A_snapshot_round_trips_with_fingerprints_placements_and_session()
    {
        var snapshot = new PoolSnapshot(
            [new DesktopSnapshot(new DesktopId(Guid.Parse(Desktop1)), "Mail", Left), new DesktopSnapshot(new DesktopId(Guid.Parse(Desktop2)), null, null)],
            [new MonitorAssignment(Left, new DesktopId(Guid.Parse(Desktop1)))],
            [
                new WindowAssignment(W(1), new DesktopId(Guid.Parse(Desktop1)), Chrome),
                new WindowAssignment(W(3), new DesktopId(Guid.Parse(Desktop2))),
            ],
            [new PinnedWindow(W(2), Calculator)],
            Session);

        var read = LayoutFormat.Read(LayoutFormat.Write(snapshot));

        Assert.NotNull(read);
        Assert.Equal(snapshot.Desktops, read.Desktops);
        Assert.Equal(snapshot.Monitors, read.Monitors);
        Assert.Equal(snapshot.Windows, read.Windows);
        Assert.Equal(snapshot.Pinned, read.Pinned);
        Assert.Equal(Session, read.TakenIn);
        Assert.Equal(LayoutChange.None, LayoutSaveCadence.Compare(snapshot, read));
    }

    [Fact]
    public void The_file_is_schema_2_and_readable()
    {
        var snapshot = new PoolSnapshot([], [], [new WindowAssignment(W(1), new DesktopId(Guid.Parse(Desktop1)), Chrome)], [], Session);

        using var json = JsonDocument.Parse(LayoutFormat.Write(snapshot));

        Assert.Equal(2, json.RootElement.GetProperty("schemaVersion").GetInt32());
        var fingerprint = json.RootElement.GetProperty("pool").GetProperty("windows")[0].GetProperty("fingerprint");
        Assert.Equal(Chrome.AppId, fingerprint.GetProperty("appId").GetString());
        Assert.Equal("Maximized", fingerprint.GetProperty("placement").GetProperty("state").GetString());
        Assert.False(fingerprint.GetProperty("placement").GetProperty("bounds").TryGetProperty("width", out _)); // Derived: not written.
        Assert.True(json.RootElement.GetProperty("pool").TryGetProperty("takenIn", out _));
    }

    [Fact]
    public void A_pool_saved_with_fingerprints_restores_after_a_Deskswap_restart()
    {
        var pool = Pool(3);
        PlaceWindow(pool, W(1), 3, Left);
        pool.AddWindow(W(2), Left);
        pool.TogglePin(W(2), Left);
        var stamped = pool.ToSnapshot().WithIdentity(w => w == W(1) ? Chrome : w == W(2) ? Calculator : null, Session);

        var read = LayoutFormat.Read(LayoutFormat.Write(stamped))!;
        var restored = DesktopPool.Restore(read, [Left, Right]);

        Assert.Equal(Chrome, Assert.Single(read.Windows).Fingerprint);
        Assert.Equal(Calculator, Assert.Single(read.Pinned!).Fingerprint);
        Assert.Equal(3, NumberOf(restored, W(1)));
        Assert.True(restored.IsPinned(W(2)));
        AssertInvariants(restored);
    }

    [Fact]
    public void A_window_without_a_fingerprint_yet_keeps_none()
    {
        var pool = Pool(2);
        pool.AddWindow(W(1), Left);

        var stamped = pool.ToSnapshot().WithIdentity(_ => null, Session);

        Assert.Null(Assert.Single(stamped.Windows).Fingerprint);
        Assert.Equal(Session, stamped.TakenIn);
    }

    [Fact]
    public void A_newer_schema_is_read_as_far_as_it_is_understood()
    {
        string newer = LayoutFormat.Write(new PoolSnapshot([], [], [new WindowAssignment(W(1), new DesktopId(Guid.Parse(Desktop1)), Chrome)]))
            .Replace("\"schemaVersion\": 2", "\"schemaVersion\": 3, \"later\": { \"x\": 1 }", StringComparison.Ordinal);

        var read = LayoutFormat.Read(newer);

        Assert.Equal(Chrome, Assert.Single(read!.Windows).Fingerprint);
    }

    [Fact]
    public void Text_that_is_not_JSON_is_refused()
    {
        Assert.ThrowsAny<JsonException>(() => LayoutFormat.Read("{ not json"));
    }

    // ---------------------------------------------------------------- classes

    [Theory]
    [InlineData("WindowsForms10.Window.8.app.0.141b42a_r6_ad1", "WindowsForms10.Window.8.app")]
    [InlineData("WindowsForms10.Window.8.app.0.2bf8098_r3_ad1", "WindowsForms10.Window.8.app")]
    [InlineData("WindowsForms10.Window.20808.app.0.33c0d9d", "WindowsForms10.Window.20808.app")]
    [InlineData("WindowsForms10.BUTTON.app.0.141b42a_r6_ad1", "WindowsForms10.BUTTON.app")]
    [InlineData("HwndWrapper[Deskswap.App;;0f9cbe7e-4a7a-4d02-a3b6-2f8c2d4e9a11]", "HwndWrapper[Deskswap.App;;]")]
    [InlineData("HwndWrapper[DefaultDomain;;9a3f2b1c-0000-4e5d-8c7b-123456789abc]", "HwndWrapper[DefaultDomain;;]")]
    [InlineData("HwndWrapper[Paint.NET.exe;UI Thread;5a7e33c4-8d38-4a3c-9b1d-0123456789ab]", "HwndWrapper[Paint.NET.exe;UI Thread;]")]
    [InlineData("ATL:00007FF6A1B2C3D0", "ATL:")]
    [InlineData("Afx:00400000:8:00010003:00000000:00000000", "Afx:")]
    [InlineData("Chrome_WidgetWin_1", "Chrome_WidgetWin_1")]
    [InlineData("Qt51518QWindowIcon", "QtQWindowIcon")]
    [InlineData("Qt660QWindowToolSaveBits", "QtQWindowToolSaveBits")]
    [InlineData("Notepad", "Notepad")]
    [InlineData("ApplicationFrameWindow", "ApplicationFrameWindow")]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", "CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("HwndWrapper[NoGuid]", "HwndWrapper[NoGuid]")]
    [InlineData("", "")]
    public void A_class_loses_what_changes_with_every_process(string className, string normalized)
    {
        Assert.Equal(normalized, WindowClasses.Normalize(className));
    }

    [Fact]
    public void Two_processes_of_the_same_WinForms_app_get_the_same_class()
    {
        Assert.Equal(
            WindowClasses.Normalize("WindowsForms10.Window.8.app.0.141b42a_r6_ad1"),
            WindowClasses.Normalize("WindowsForms10.Window.8.app.0.3a4b5c6_r9_ad1"));
    }

    // ---------------------------------------------------------------- when it is written (m4-plan §2.7)

    [Fact]
    public void The_first_check_writes()
    {
        var cadence = new LayoutSaveCadence();

        Assert.True(cadence.IsDue(Snapshot(Chrome), Start));
    }

    [Fact]
    public void Nothing_changed_writes_nothing()
    {
        var cadence = Saved(Snapshot(Chrome));

        Assert.False(cadence.IsDue(Snapshot(Chrome), Start.AddMinutes(5)));
    }

    [Fact]
    public void A_title_change_alone_does_not_trigger_the_2_second_save()
    {
        var cadence = Saved(Snapshot(Chrome));
        var renamed = Snapshot(Chrome with { Title = "News - Google Chrome" });

        Assert.Equal(LayoutChange.IdentityOnly, LayoutSaveCadence.Compare(Snapshot(Chrome), renamed));
        Assert.False(cadence.IsDue(renamed, Start.AddSeconds(2)));
        Assert.False(cadence.IsDue(renamed, Start.AddSeconds(59)));
    }

    [Fact]
    public void A_title_change_is_written_once_a_minute_has_passed()
    {
        var cadence = Saved(Snapshot(Chrome));
        var renamed = Snapshot(Chrome with { Title = "News - Google Chrome" });

        Assert.True(cadence.IsDue(renamed, Start.AddMinutes(1)));
    }

    [Fact]
    public void Browsing_for_a_minute_writes_at_most_twice()
    {
        var cadence = new LayoutSaveCadence();
        int writes = 0;
        for (int second = 0; second <= 60; second += 2) // The app checks every 2 s; the title changes every time.
        {
            var now = Start.AddSeconds(second);
            var current = Snapshot(Chrome with { Title = $"Tab {second} - Google Chrome" });
            if (cadence.IsDue(current, now))
            {
                cadence.Saved(current, now);
                writes++;
            }
        }

        Assert.InRange(writes, 1, 2);
    }

    [Fact]
    public void A_window_moved_or_maximized_is_an_identity_change_too()
    {
        var cadence = Saved(Snapshot(Chrome));
        var moved = Snapshot(Chrome with { Placement = new WindowPlacement(ScreenRect.FromSize(50, 50, 800, 600), WindowShowState.Normal) });

        Assert.Equal(LayoutChange.IdentityOnly, LayoutSaveCadence.Compare(Snapshot(Chrome), moved));
        Assert.False(cadence.IsDue(moved, Start.AddSeconds(2)));
    }

    [Fact]
    public void A_window_moved_to_another_desktop_is_written_at_the_next_check()
    {
        var cadence = Saved(Snapshot(Chrome));
        var moved = Snapshot(Chrome) with { Windows = [new WindowAssignment(W(1), new DesktopId(Guid.Parse(Desktop2)), Chrome)] };

        Assert.Equal(LayoutChange.Pool, LayoutSaveCadence.Compare(Snapshot(Chrome), moved));
        Assert.True(cadence.IsDue(moved, Start.AddSeconds(2)));
    }

    [Fact]
    public void A_new_window_a_closed_window_and_a_pin_are_pool_changes()
    {
        var before = Snapshot(Chrome);
        var opened = before with { Windows = [.. before.Windows, new WindowAssignment(W(2), new DesktopId(Guid.Parse(Desktop1)))] };
        var closed = before with { Windows = [] };
        var pinned = before with { Pinned = [new PinnedWindow(W(2))] };

        Assert.Equal(LayoutChange.Pool, LayoutSaveCadence.Compare(before, opened));
        Assert.Equal(LayoutChange.Pool, LayoutSaveCadence.Compare(before, closed));
        Assert.Equal(LayoutChange.Pool, LayoutSaveCadence.Compare(before, pinned));
    }

    [Fact]
    public void A_desktop_renamed_or_a_monitor_switched_is_a_pool_change()
    {
        var before = Snapshot(Chrome);
        var renamed = before with { Desktops = [before.Desktops[0] with { Name = "Mail" }, before.Desktops[1]] };
        var switched = before with { Monitors = [new MonitorAssignment(Left, new DesktopId(Guid.Parse(Desktop2)))] };

        Assert.Equal(LayoutChange.Pool, LayoutSaveCadence.Compare(before, renamed));
        Assert.Equal(LayoutChange.Pool, LayoutSaveCadence.Compare(before, switched));
    }

    [Fact]
    public void A_window_read_for_the_first_time_is_an_identity_change()
    {
        var unread = Snapshot(null);

        Assert.Equal(LayoutChange.IdentityOnly, LayoutSaveCadence.Compare(unread, Snapshot(Chrome)));
    }

    [Fact]
    public void A_failed_write_is_tried_again_at_the_next_check()
    {
        var cadence = Saved(Snapshot(Chrome));

        cadence.Forget();

        Assert.True(cadence.IsDue(Snapshot(Chrome), Start.AddSeconds(2)));
    }

    // ---------------------------------------------------------------- boot and sign-in (m4-plan §2.1.2)

    [Fact]
    public void The_same_sign_in_is_the_same_session()
    {
        var later = Session with { BootTime = Session.BootTime.AddSeconds(1) }; // The time since boot, read again.

        Assert.True(later.IsSameSession(Session));
    }

    [Fact]
    public void Another_sign_in_is_another_session_even_in_the_same_boot()
    {
        var signedInAgain = Session with { SignInTime = Session.SignInTime!.Value.AddHours(3) };

        Assert.False(signedInAgain.IsSameSession(Session));
    }

    [Fact]
    public void A_reboot_is_another_session()
    {
        var rebooted = new SessionStamp(Session.BootTime.AddHours(9), Session.SignInTime!.Value.AddHours(9));

        Assert.False(rebooted.IsSameSession(Session));
    }

    [Fact]
    public void Without_sign_in_times_the_boot_time_decides()
    {
        var mine = Session with { SignInTime = null };

        Assert.True(mine.IsSameSession(Session with { BootTime = Session.BootTime.AddSeconds(30) }));
        Assert.False(mine.IsSameSession(Session with { BootTime = Session.BootTime.AddMinutes(30) }));
    }

    [Fact]
    public void A_schema_1_file_is_never_the_same_session()
    {
        Assert.False(Session.IsSameSession(LayoutFormat.Read(SchemaOne)!.TakenIn));
    }

    private static DateTime Start { get; } = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);

    private static PoolSnapshot Snapshot(WindowFingerprint? fingerprint) => new(
        [new DesktopSnapshot(new DesktopId(Guid.Parse(Desktop1)), null, Left), new DesktopSnapshot(new DesktopId(Guid.Parse(Desktop2)), null, Right)],
        [new MonitorAssignment(Left, new DesktopId(Guid.Parse(Desktop1))), new MonitorAssignment(Right, new DesktopId(Guid.Parse(Desktop2)))],
        [new WindowAssignment(W(1), new DesktopId(Guid.Parse(Desktop1)), fingerprint)],
        [],
        Session);

    private static LayoutSaveCadence Saved(PoolSnapshot snapshot)
    {
        var cadence = new LayoutSaveCadence();
        Assert.True(cadence.IsDue(snapshot, Start));
        cadence.Saved(snapshot, Start);
        return cadence;
    }
}

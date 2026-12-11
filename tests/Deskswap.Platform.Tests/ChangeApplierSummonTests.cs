using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>
/// Design §5.4: a window Deskswap hid that is brought to the front while still hidden (a Store app's taskbar button
/// stays while its window is hidden, and clicking it does that) asks for attention. The windows here are the test's own,
/// off screen.
/// </summary>
public sealed unsafe class ChangeApplierSummonTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "deskswap-tests", Guid.NewGuid().ToString("N"));
    private readonly List<HWND> _windows = [];
    private readonly HiddenWindowJournal _journal;
    private readonly ChangeApplier _applier;

    public ChangeApplierSummonTests()
    {
        _journal = new HiddenWindowJournal(Path.Combine(_directory, "journal.dat"));
        _applier = new ChangeApplier(_journal);
    }

    [Fact]
    public void A_hidden_window_of_the_journal_counts_as_shown_once_summoned()
    {
        var window = Create(visible: false);
        _journal.Record([JournalEntry.For(window, "Calculator")]);

        Assert.True(_applier.Summon(window));

        Assert.True(_applier.IsShowPending(window)); // The pool sees it as visible: it follows it to its desktop.
        Assert.True(_applier.IsSummoned(window)); // Not an app ping-ponging: the "no ping-pong" rule leaves it alone.
        Assert.False(_applier.Summon(window)); // Once is enough.
    }

    [Fact]
    public void A_summoned_window_comes_back_in_front_of_the_rest_of_its_desktop()
    {
        var summoned = Create(visible: false);
        var other = Create(visible: false);
        _applier.Apply(new PoolChanges([summoned, other], [], [], null, []), MonitorLayout.Capture());

        Assert.True(_applier.Summon(summoned));

        Assert.Equal([other, summoned], _applier.StackingOrder([summoned, other])); // Bottom-most first.
    }

    [Fact]
    public void A_window_clicked_right_after_Deskswap_hid_it_is_summoned()
    {
        var window = Create(visible: false);
        _applier.Apply(new PoolChanges([window], [], [], null, []), MonitorLayout.Capture()); // Its hide's grace period.

        Assert.True(_applier.Summon(window)); // It is hidden: only a click or its app brings a hidden window forward.
    }

    [Fact]
    public void A_window_in_front_before_its_hide_landed_is_not_summoned()
    {
        // Issue #33: the window in front was hidden (or the overview closed) and Windows handed the focus to this one
        // while its hide was still on its way. By the time Deskswap looks it is hidden, but nobody asked for it.
        var window = Create(visible: true);
        _applier.Apply(new PoolChanges([window], [], [], null, []), MonitorLayout.Capture());
        Assert.True(_applier.IsHideInFlight(window));

        Assert.True(PumpUntil(() => !WindowInspector.IsVisible((nint)window.Handle)));
        Assert.False(_applier.Summon(window)); // Its hide event hasn't been seen yet: it was in front before.

        _applier.NoteHidden((nint)window.Handle); // The hide event, before a later foreground event.
        Assert.False(_applier.IsHideInFlight(window));
        Assert.True(_applier.Summon(window)); // Now only a click or its app can bring it forward.
    }

    [Fact]
    public void A_summoned_minimized_window_comes_back_restored()
    {
        var window = Create(visible: true);
        PInvoke.ShowWindowAsync(new HWND((nint)window.Handle), SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
        Assert.True(PumpUntil(() => WindowInspector.IsMinimized((nint)window.Handle)));
        var layout = MonitorLayout.Capture();
        _applier.Apply(new PoolChanges([window], [], [], null, []), layout);
        PumpUntil(() => !WindowInspector.IsVisible((nint)window.Handle));
        Assert.True(WindowInspector.IsMinimized((nint)window.Handle));
        _applier.NoteHidden((nint)window.Handle);

        Assert.True(_applier.Summon(window));
        _applier.Apply(new PoolChanges([], [], [window], null, []), layout);

        Assert.True(PumpUntil(() => WindowInspector.IsVisible((nint)window.Handle) && !WindowInspector.IsMinimized((nint)window.Handle)));
        Assert.False(_applier.IsSummoned(window));
    }

    [Fact]
    public void Windows_Deskswap_did_not_hide_or_that_are_visible_are_not_summoned()
    {
        var notHidden = Create(visible: false);
        var visible = Create(visible: true);
        _journal.Record([JournalEntry.For(visible, "Shown by its app")]);

        Assert.False(_applier.Summon(notHidden));
        Assert.False(_applier.Summon(visible));
    }

    public void Dispose()
    {
        _applier.Dispose();
        _journal.Dispose();
        foreach (var window in _windows)
        {
            PInvoke.DestroyWindow(window);
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    /// <summary>Runs this thread's messages (its windows' posted shows and hides) until a condition holds.</summary>
    private static bool PumpUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                return false;
            }

            while (PInvoke.PeekMessage(out var message, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                PInvoke.TranslateMessage(message);
                PInvoke.DispatchMessage(message);
            }

            Thread.Sleep(10);
        }

        return true;
    }

    private WindowId Create(bool visible)
    {
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
            "STATIC",
            "Deskswap summon test",
            WINDOW_STYLE.WS_POPUP | (visible ? WINDOW_STYLE.WS_VISIBLE : 0),
            -32000,
            -32000,
            8,
            8,
            HWND.Null,
            null,
            null,
            null);
        Assert.False(hwnd.IsNull);
        _windows.Add(hwnd);
        Assert.True(WindowInspector.TryGetId((nint)hwnd.Value, out var id));
        return id;
    }
}

using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>
/// Design §7: owned windows (dialogs, bubbles) leave and come back with their owner. Windows doesn't do it: hiding a
/// window leaves the windows it owns on screen. The windows here are the test's own, off screen.
/// </summary>
public sealed unsafe class ChangeApplierOwnedTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "deskswap-tests", Guid.NewGuid().ToString("N"));
    private readonly List<HWND> _windows = [];
    private readonly HiddenWindowJournal _journal;
    private readonly ChangeApplier _applier;
    private readonly MonitorLayout _layout = MonitorLayout.Capture();

    public ChangeApplierOwnedTests()
    {
        _journal = new HiddenWindowJournal(Path.Combine(_directory, "journal.dat"));
        _applier = new ChangeApplier(_journal);
    }

    [Fact]
    public void Windows_leaves_owned_windows_on_screen_when_their_owner_is_hidden()
    {
        // Why Deskswap does it itself.
        var owner = Create(HWND.Null);
        var dialog = Create(Handle(owner));

        WindowOperations.Hide(owner);

        Assert.True(PumpUntil(() => !Visible(owner)));
        Assert.True(Visible(dialog));
    }

    [Fact]
    public void An_owned_window_leaves_with_its_owner_and_is_journaled_first()
    {
        var owner = Create(HWND.Null);
        var dialog = Create(Handle(owner));

        _applier.Apply(Hide(owner), _layout);

        Assert.True(PumpUntil(() => !Visible(owner) && !Visible(dialog)));
        Assert.Contains(dialog, _journal.Windows); // Recoverable like any window Deskswap hides (design §8).
        Assert.Equal(1, _applier.LastCost.OwnedHidden);
        Assert.False(_applier.Summon(dialog)); // No taskbar button: it comes back with its owner, not on its own.
    }

    [Fact]
    public void An_owned_window_comes_back_with_its_owner_above_it()
    {
        var owner = Create(HWND.Null);
        var dialog = Create(Handle(owner));
        _applier.Apply(Hide(owner), _layout);
        PumpUntil(() => !Visible(owner) && !Visible(dialog));

        _applier.Apply(Show(owner), _layout);

        Assert.True(PumpUntil(() => Visible(owner) && Visible(dialog)));
        Assert.True(IsAbove(dialog, owner));
        _applier.ForgetShown();
        Assert.DoesNotContain(dialog, _journal.Windows);
    }

    [Fact]
    public void An_owned_window_that_appears_while_its_owner_is_hidden_is_hidden_too()
    {
        var owner = Create(HWND.Null);
        _applier.Apply(Hide(owner), _layout);
        PumpUntil(() => !Visible(owner));
        var toast = Create(Handle(owner)); // Opened late: a toast, or a dialog its app opened.

        var changes = _applier.ReconcileOwned();

        Assert.Equal([toast], changes.Hide);
        Assert.True(PumpUntil(() => !Visible(toast)));
        Assert.Contains(toast, _journal.Windows);

        _applier.Apply(Show(owner), _layout);
        Assert.True(PumpUntil(() => Visible(owner) && Visible(toast)));
    }

    [Fact]
    public void A_window_with_a_modal_dialog_open_gives_the_focus_to_the_dialog()
    {
        var owner = Create(HWND.Null);
        var dialog = Create(Handle(owner));
        PInvoke.EnableWindow(Handle(owner), false); // What a modal dialog does to its owner.
        _applier.Apply(Hide(owner), _layout);
        PumpUntil(() => !Visible(owner) && !Visible(dialog));
        var monitor = _layout.Primary.Id;

        _applier.Apply(new PoolChanges([], [], [owner], new FocusRequest(monitor), []), _layout);

        Assert.True(_applier.LastCost.FocusedOwned);
    }

    [Fact]
    public void Show_all_windows_shows_owned_windows_above_their_owner()
    {
        var owner = Create(HWND.Null);
        var dialog = Create(Handle(owner));
        _applier.Apply(Hide(owner), _layout);
        PumpUntil(() => !Visible(owner) && !Visible(dialog));

        Assert.Equal(2, _applier.ShowAll());

        Assert.True(Visible(owner) && Visible(dialog));
        Assert.True(IsAbove(dialog, owner));
        Assert.Empty(_journal.Windows);
    }

    public void Dispose()
    {
        _applier.Dispose();
        _journal.Dispose();
        foreach (var window in Enumerable.Reverse(_windows))
        {
            PInvoke.DestroyWindow(window);
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static PoolChanges Hide(WindowId window) => new([window], [], [], null, []);

    private static PoolChanges Show(WindowId window) => new([], [], [window], null, []);

    private static HWND Handle(WindowId window) => new((nint)window.Handle);

    private static bool Visible(WindowId window) => WindowInspector.IsVisible((nint)window.Handle);

    private static bool IsAbove(WindowId upper, WindowId lower)
    {
        var order = WindowInspector.EnumerateTopLevel().ToList(); // Top-most first.
        return order.IndexOf((nint)upper.Handle) < order.IndexOf((nint)lower.Handle);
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

    /// <summary>Creates a visible, titled window off screen; owned by <paramref name="owner"/> unless it is null.</summary>
    private WindowId Create(HWND owner)
    {
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
            "STATIC",
            "Deskswap owned-window test",
            WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE,
            -32000,
            -32000,
            8,
            8,
            owner,
            null,
            null,
            null);
        Assert.False(hwnd.IsNull);
        _windows.Add(hwnd);
        Assert.True(WindowInspector.TryGetId((nint)hwnd.Value, out var id));
        return id;
    }
}

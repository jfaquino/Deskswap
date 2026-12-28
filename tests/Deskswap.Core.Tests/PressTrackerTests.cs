namespace Deskswap.Core.Tests;

/// <summary>Design §5.3: which clicks and Enters can open an app.</summary>
public class PressTrackerTests
{
    private const long Taskbar = 1;
    private const long Launcher = 2;
    private const long Editor = 3;
    private const long Overlay = 4;
    private static readonly KeyReading Up = new(false, false);
    private static readonly KeyReading Down = new(true, true);
    private static readonly KeyReading Held = new(true, false);
    private static readonly KeyReading Tapped = new(false, true); // Down and up again since the last reading.

    private readonly PressTracker _tracker = new((window, inFront) => window switch
    {
        Taskbar => new("explorer", "Shell_TrayWnd", IsShell: true, HasKeyboard: inFront == Taskbar, HasOrdinaryWindow: true),
        Launcher => new("Launcher", "Popup", IsShell: false, HasKeyboard: inFront == Launcher, HasOrdinaryWindow: false),
        Editor => new("editor", "Main", IsShell: false, HasKeyboard: inFront == Editor, HasOrdinaryWindow: true),
        Overlay => new("overlay", "Widget", IsShell: false, HasKeyboard: inFront == Overlay, HasOrdinaryWindow: false),
        _ => null,
    });

    public PressTrackerTests() => _tracker.Start(Up, Up);

    [Theory]
    [InlineData(true, false, true, true)] // Taskbar, desktop; File Explorer too, which has ordinary windows.
    [InlineData(false, true, false, true)] // Start, Search, a launcher.
    [InlineData(false, true, true, false)] // An app the user works in.
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, false)] // An overlay, the touch keyboard.
    public void What_can_open_apps(bool isShell, bool hasKeyboard, bool hasOrdinaryWindow, bool canOpenApps) =>
        Assert.Equal(canOpenApps, new PressedWindow("app", "Class", isShell, hasKeyboard, hasOrdinaryWindow).CanOpenApps);

    [Theory]
    [InlineData(Taskbar, Editor, "click in explorer (Shell_TrayWnd)")]
    [InlineData(Launcher, Launcher, "click in Launcher (Popup)")]
    [InlineData(Editor, Editor, null)]
    [InlineData(Overlay, Editor, null)]
    [InlineData(0, 0, null)]
    public void A_click_counts_by_the_window_under_the_cursor(long underCursor, long inFront, string? expected)
    {
        var press = Assert.Single(Read(0, click: Down, underCursor: underCursor, inFront: inFront));

        Assert.Equal(expected, press.Launch?.Describe());
        Assert.Equal(underCursor == 0 ? null : underCursor, press.ClickedOn);
    }

    [Theory]
    [InlineData(Launcher, Editor, "Enter in Launcher (Popup)")]
    [InlineData(Taskbar, Editor, "Enter in explorer (Shell_TrayWnd)")]
    [InlineData(Editor, Taskbar, null)] // Where the cursor is doesn't matter.
    public void Enter_counts_by_the_window_in_front(long inFront, long underCursor, string? expected)
    {
        var press = Assert.Single(Read(0, enter: Down, underCursor: underCursor, inFront: inFront));

        Assert.Equal(expected, press.Launch?.Describe());
        Assert.Null(press.ClickedOn);
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(500, false)] // Too long ago to tell.
    public void A_launcher_that_closed_at_once_still_got_the_press(int later, bool counts)
    {
        Read(0, inFront: Launcher, underCursor: Launcher);

        var presses = Read(later, click: Tapped, enter: Tapped, inFront: Editor, underCursor: Editor);

        Assert.Equal(2, presses.Count);
        Assert.All(presses, p => Assert.Equal(counts, p.Launch is not null));
    }

    [Fact]
    public void A_held_press_stays_what_it_was_when_it_went_down()
    {
        var first = Assert.Single(Read(0, click: Down, underCursor: Editor, inFront: Editor));

        Assert.False(first.IsHeld);
        Assert.Equal([first with { IsHeld = true }], Read(30, click: Held, underCursor: Taskbar, inFront: Editor)); // Dragged over the taskbar.
        Assert.Empty(Read(60, underCursor: Taskbar, inFront: Editor));
        Assert.NotNull(Assert.Single(Read(90, click: Down, underCursor: Taskbar, inFront: Editor)).Launch);
    }

    [Fact]
    public void Repeats_and_the_release_are_not_new_presses()
    {
        Assert.False(Assert.Single(Read(0, enter: Down, inFront: Launcher)).IsHeld);

        Assert.True(Assert.Single(Read(30, enter: Down, inFront: Launcher)).IsHeld); // Windows says "went down" again.
        Assert.Empty(Read(60, enter: Tapped, inFront: Launcher)); // Repeated, then released.
        Assert.Empty(Read(90, inFront: Launcher));
        Assert.False(Assert.Single(Read(120, enter: Tapped, inFront: Launcher)).IsHeld);
        Assert.False(Assert.Single(Read(150, enter: Tapped, inFront: Launcher)).IsHeld); // Two quick taps are two presses.
    }

    [Fact]
    public void The_release_of_a_key_held_since_before_it_started_does_not_count()
    {
        _tracker.Start(Up, Down);

        Assert.Empty(Read(0, enter: Tapped, inFront: Launcher));
    }

    [Fact]
    public void What_was_pressed_before_it_started_does_not_count_even_if_still_held()
    {
        _tracker.Start(Up, Down);

        Assert.Empty(Read(0, enter: Held, inFront: Launcher));
        Assert.Empty(Read(30, enter: Down, inFront: Launcher)); // The key repeats.
        Assert.Empty(Read(60, inFront: Launcher));
        Assert.Single(Read(90, enter: Down, inFront: Launcher));
    }

    private IReadOnlyList<Press> Read(int ms, KeyReading click = default, KeyReading enter = default, long underCursor = 0, long inFront = 0) =>
        _tracker.Read(click, enter, underCursor, inFront, TimeSpan.FromMilliseconds(ms));
}

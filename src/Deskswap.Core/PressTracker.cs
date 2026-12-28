namespace Deskswap.Core;

/// <summary>What Windows says about a key or mouse button.</summary>
/// <param name="IsDown">It is down now.</param>
/// <param name="WentDown">It went down since it was last read, as far as Windows still knows.</param>
public readonly record struct KeyReading(bool IsDown, bool WentDown);

/// <summary>The window a click or Enter went to, as far as it tells whether that can open an app.</summary>
/// <param name="App">The name of its program, for the log.</param>
/// <param name="WindowClass">Its class, for the log.</param>
/// <param name="IsShell">It belongs to the program that is Windows' shell: taskbar, tray, desktop and File Explorer.</param>
/// <param name="HasKeyboard">Its app has the window in front.</param>
/// <param name="HasOrdinaryWindow">Its app has a window of the kind that gets a taskbar button.</param>
public sealed record PressedWindow(string App, string WindowClass, bool IsShell, bool HasKeyboard, bool HasOrdinaryWindow)
{
    /// <summary>
    /// Gets a value indicating whether a press there can open an app. The shell can. So can a launcher (Start, Search,
    /// PowerToys' launchers, a tray app's menu), which is known by what it is, not by name: it takes the keyboard, and its
    /// app has no ordinary window. An app with one is an app the user works in, and what takes no keyboard is an overlay or
    /// the touch keyboard.
    /// </summary>
    public bool CanOpenApps => IsShell || (HasKeyboard && !HasOrdinaryWindow);
}

/// <summary>A click or Enter that can open an app.</summary>
/// <param name="IsEnter">It was Enter, not a click.</param>
/// <param name="Window">Where it went.</param>
public sealed record LaunchPress(bool IsEnter, PressedWindow Window)
{
    /// <summary>Describes it for the log, without any title.</summary>
    /// <returns>For example "click in explorer (Shell_TrayWnd)".</returns>
    public string Describe() => $"{(IsEnter ? "Enter" : "click")} in {Window.App} ({Window.WindowClass})";
}

/// <summary>A click or Enter, reported when it goes down and at every reading while it is held.</summary>
/// <param name="ClickedOn">The window clicked; <see langword="null"/> for Enter, or if there is none.</param>
/// <param name="Launch">What it was, if it can open an app.</param>
/// <param name="IsHeld">It was reported before and is still down: not another press.</param>
public sealed record Press(long? ClickedOn, LaunchPress? Launch, bool IsHeld = false);

/// <summary>
/// Turns readings of the mouse buttons and Enter, a few tens of ms apart, into presses and the windows they went to.
/// A launcher closes as soon as it gets Enter, so by the next reading another window may be in front: the windows of the
/// reading before count too. Deterministic. Not thread-safe.
/// </summary>
/// <param name="inspect">Tells what a window is, given the window in front; <see langword="null"/> if a press there never counts.</param>
public sealed class PressTracker(Func<long, long, PressedWindow?> inspect)
{
    private (long UnderCursor, long InFront, TimeSpan At)? _before;
    private bool _clickWasDown;
    private bool _enterWasDown;
    private Press? _click;
    private Press? _enter;

    /// <summary>Gets how old the reading before may be to say where a press went.</summary>
    public static TimeSpan MaxAge { get; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Starts over: what was pressed before now, and what is still held, isn't reported.</summary>
    /// <param name="click">The mouse buttons.</param>
    /// <param name="enter">Enter.</param>
    public void Start(KeyReading click, KeyReading enter)
    {
        _before = null;
        (_click, _enter) = (null, null);
        (_clickWasDown, _enterWasDown) = (click.IsDown, enter.IsDown);
    }

    /// <summary>Takes a reading.</summary>
    /// <param name="click">The mouse buttons.</param>
    /// <param name="enter">Enter.</param>
    /// <param name="underCursor">The top-level window under the cursor; 0 if none.</param>
    /// <param name="inFront">The window in front; 0 if none.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The presses: new ones, and those still held.</returns>
    public IReadOnlyList<Press> Read(KeyReading click, KeyReading enter, long underCursor, long inFront, TimeSpan now)
    {
        var before = _before is { } b && now - b.At <= MaxAge ? b : (UnderCursor: 0, InFront: 0, At: now);
        _before = (underCursor, inFront, now);

        Follow(click, ref _clickWasDown, ref _click, () => new Press(
            underCursor == 0 ? null : underCursor,
            LaunchFrom(isEnter: false, underCursor, inFront) ?? LaunchFrom(isEnter: false, before.UnderCursor, before.InFront)));
        Follow(enter, ref _enterWasDown, ref _enter, () => new Press(
            null,
            LaunchFrom(isEnter: true, inFront, inFront) ?? LaunchFrom(isEnter: true, before.InFront, before.InFront)));
        return _click is null && _enter is null ? [] : [.. new[] { _click, _enter }.OfType<Press>()];
    }

    private static void Follow(KeyReading key, ref bool wasDown, ref Press? press, Func<Press> read)
    {
        if (wasDown)
        {
            // A held Enter repeats, and Windows may call each repeat "went down": that is no new press, nor is one just
            // before the release. A key really pressed again within one reading is missed, which is the safe side.
            press = key.IsDown && press is not null ? press with { IsHeld = true } : null;
        }
        else
        {
            press = key.IsDown || key.WentDown ? read() : null; // Down now, or down and up again since the last reading.
        }

        wasDown = key.IsDown;
    }

    private LaunchPress? LaunchFrom(bool isEnter, long window, long inFront) =>
        window != 0 && inspect(window, inFront) is { CanOpenApps: true } where ? new LaunchPress(isEnter, where) : null;
}

namespace Deskswap.Core;

/// <summary>
/// Remembers the order of the windows' taskbar buttons, so that a desktop shown again gets its buttons back in the
/// same order (design §9). Windows adds a window's button at the end of its monitor's taskbar whenever the window is
/// shown, and takes it off when it is hidden. Deskswap follows those rules: a window goes to the end when it appears,
/// when its app shows it again, or when it moves to another monitor. It also learns the order the taskbar shows after
/// the user presses it (<see cref="Learn"/>), so buttons the user dragged keep their new places.
/// Showing a desktop's windows again in this order (<see cref="Order"/>), one after the other, puts their buttons back
/// as they were. Not thread-safe.
/// </summary>
public sealed class TaskbarOrder
{
    private readonly Dictionary<WindowId, Entry> _entries = [];
    private long _nextRank;

    /// <summary>Gets how many windows are remembered.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Updates the order from an observation of every window Deskswap follows, visible or hidden by Deskswap. A window
    /// not seen before goes to the end, and so does one that is visible again without Deskswap showing it, or visible on
    /// another monitor than before: Windows gave it a new button at the end. Several such windows go in the order
    /// their processes started (the best guess there is: apps usually open their first window as they start), then in
    /// the observation's order. Windows missing from the observation are forgotten: they closed, or their app hid them,
    /// and get a new button when they come back.
    /// </summary>
    /// <param name="windows">The windows.</param>
    /// <param name="isShowPending">Whether Deskswap asked to show a window and it may not have landed yet.</param>
    /// <returns>The windows that went to the end, in their new order, and why (for the log).</returns>
    public IReadOnlyList<TaskbarMove> Observe(IReadOnlyList<ObservedWindow> windows, Func<WindowId, bool> isShowPending)
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(isShowPending);

        var appeared = new List<(ObservedWindow Window, int Index, TaskbarMoveReason Reason)>();
        var seen = new HashSet<WindowId>();
        for (int i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (!seen.Add(window.Id))
            {
                continue;
            }

            if (!_entries.TryGetValue(window.Id, out var entry))
            {
                appeared.Add((window, i, TaskbarMoveReason.New));
            }
            else if (window.IsVisible && !entry.IsVisible && !isShowPending(window.Id))
            {
                appeared.Add((window, i, TaskbarMoveReason.ShownByItsApp));
            }
            else if (window.IsVisible && entry.IsVisible && entry.Monitor != window.Monitor)
            {
                appeared.Add((window, i, TaskbarMoveReason.OtherMonitor));
            }
            else
            {
                _entries[window.Id] = entry with { IsVisible = window.IsVisible, Monitor = window.IsVisible ? window.Monitor : entry.Monitor };
            }
        }

        foreach (var gone in _entries.Keys.Where(w => !seen.Contains(w)).ToList())
        {
            _entries.Remove(gone);
        }

        var moves = new List<TaskbarMove>();
        foreach (var (window, _, reason) in appeared.OrderBy(a => a.Window.Id.ProcessStartTicks).ThenBy(a => a.Index))
        {
            _entries[window.Id] = new Entry(++_nextRank, window.Monitor, window.IsVisible);
            moves.Add(new TaskbarMove(window.Id, reason));
        }

        return moves;
    }

    /// <summary>
    /// Notes that Deskswap is about to show windows (in <see cref="Order"/>, which keeps their buttons in place) or has
    /// hidden them, so the next observation doesn't take them for windows their apps showed.
    /// </summary>
    /// <param name="windows">The windows.</param>
    /// <param name="visible">Whether they are being shown.</param>
    public void SetVisible(IEnumerable<WindowId> windows, bool visible)
    {
        ArgumentNullException.ThrowIfNull(windows);
        foreach (var window in windows)
        {
            if (_entries.TryGetValue(window, out var entry))
            {
                _entries[window] = entry with { IsVisible = visible };
            }
        }
    }

    /// <summary>
    /// Notes that windows were shown in a given order other than <see cref="Order"/> (e.g. "Show all windows" shows
    /// them in stacking order): their buttons went to the end, in that order.
    /// </summary>
    /// <param name="inShowOrder">The windows, in the order they were shown.</param>
    public void Appended(IEnumerable<WindowId> inShowOrder)
    {
        ArgumentNullException.ThrowIfNull(inShowOrder);
        foreach (var window in inShowOrder)
        {
            if (_entries.TryGetValue(window, out var entry))
            {
                _entries[window] = entry with { Rank = ++_nextRank, IsVisible = true };
            }
        }
    }

    /// <summary>
    /// Notes that Deskswap moved a window to another monitor. Moving windows in <see cref="Order"/> keeps their buttons'
    /// order on the new monitor's taskbar, so their place here stays.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="monitor">The monitor it is on now.</param>
    public void Moved(WindowId window, MonitorId monitor)
    {
        if (_entries.TryGetValue(window, out var entry))
        {
            _entries[window] = entry with { Monitor = monitor };
        }
    }

    /// <summary>
    /// Learns the order the user sees on a taskbar, drags included (design §9): the windows take, among themselves, the
    /// places they already hold, in the order given. Other windows keep theirs. Windows not remembered yet are left out.
    /// </summary>
    /// <param name="leftToRight">The windows of one taskbar, in its buttons' order.</param>
    /// <returns><see langword="true"/> if the order changed.</returns>
    public bool Learn(IReadOnlyList<WindowId> leftToRight)
    {
        ArgumentNullException.ThrowIfNull(leftToRight);
        var known = leftToRight.Distinct().Where(_entries.ContainsKey).ToList();
        var ranks = known.Select(w => _entries[w].Rank).Order().ToList();
        bool changed = false;
        for (int i = 0; i < known.Count; i++)
        {
            var entry = _entries[known[i]];
            if (entry.Rank != ranks[i])
            {
                _entries[known[i]] = entry with { Rank = ranks[i] };
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Sorts windows into their buttons' order, left to right. Windows not remembered yet come last, in the order
    /// given.
    /// </summary>
    /// <param name="windows">The windows.</param>
    /// <returns>The windows, first button first.</returns>
    public IReadOnlyList<WindowId> Order(IEnumerable<WindowId> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        return [.. windows.Select((w, i) => (Window: w, Index: i))
            .OrderBy(x => _entries.TryGetValue(x.Window, out var entry) ? entry.Rank : long.MaxValue)
            .ThenBy(x => x.Index)
            .Select(x => x.Window)];
    }

    /// <summary>Gets the monitor whose taskbar shows (or last showed) a window's button.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The monitor, or <see langword="null"/> if the window isn't remembered.</returns>
    public MonitorId? MonitorOf(WindowId window) => _entries.TryGetValue(window, out var entry) ? entry.Monitor : null;

    /// <summary>Gets the windows visible on a monitor, as last seen, in their buttons' order.</summary>
    /// <param name="monitor">The monitor.</param>
    /// <returns>The windows, first button first.</returns>
    public IReadOnlyList<WindowId> VisibleOn(MonitorId monitor) =>
        [.. _entries.Where(e => e.Value.IsVisible && e.Value.Monitor == monitor).OrderBy(e => e.Value.Rank).Select(e => e.Key)];

    /// <summary>A window's place: higher ranks are further right.</summary>
    /// <param name="Rank">The place.</param>
    /// <param name="Monitor">The monitor whose taskbar shows the button (where the window was last seen visible).</param>
    /// <param name="IsVisible">Whether the window was visible when last seen, or is being shown by Deskswap.</param>
    private readonly record struct Entry(long Rank, MonitorId Monitor, bool IsVisible);
}

/// <summary>A window <see cref="TaskbarOrder"/> put at the end of the taskbar's order.</summary>
/// <param name="Window">The window.</param>
/// <param name="Reason">Why.</param>
public readonly record struct TaskbarMove(WindowId Window, TaskbarMoveReason Reason);

/// <summary>Why a window went to the end of the taskbar's order.</summary>
public enum TaskbarMoveReason
{
    /// <summary>Seen for the first time.</summary>
    New,

    /// <summary>Visible again without Deskswap showing it.</summary>
    ShownByItsApp,

    /// <summary>Visible on another monitor than before, without Deskswap moving it.</summary>
    OtherMonitor,
}

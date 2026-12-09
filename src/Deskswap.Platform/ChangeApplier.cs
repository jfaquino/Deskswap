using System.Diagnostics;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>
/// Applies <see cref="PoolChanges"/> to real windows in the order the safety rules require (design §8): journal,
/// hide, relocate, show, focus, forget. Nothing here waits for another app (design §12): hides and shows are requests
/// each app carries out when it gets to them, and the journal is written to disk only before a hide.
/// </summary>
/// <param name="journal">The write-ahead journal of hidden windows.</param>
public sealed class ChangeApplier(HiddenWindowJournal journal) : IDisposable
{
    private readonly HiddenWindowJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly StackingAnchors _anchors = new();

    /// <summary>
    /// Stacking rank of each hidden window, recorded just before it was hidden: higher was closer to the top.
    /// Hiding changes the z-order (Windows activates and raises the next window), so it can't be read back later.
    /// </summary>
    private readonly Dictionary<WindowId, long> _stackRank = [];
    private long _nextRank;

    /// <summary>When each window was last hidden, to tell Deskswap's own hide apart from an app showing itself.</summary>
    private readonly Dictionary<WindowId, long> _hiddenAt = [];

    /// <summary>When each window was last asked to show, while its app may not have got to it yet.</summary>
    private readonly Dictionary<WindowId, long> _shownAt = [];

    /// <summary>How long a hide or show may take to land (both are asynchronous).</summary>
    private static readonly TimeSpan HideGracePeriod = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Gets a value indicating whether Deskswap asked to hide this window moments ago. Such a window may still look
    /// visible because the hide is asynchronous; it must not be mistaken for a window asking for attention.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>
    /// <see langword="true"/> while the hide may still be in flight: shortly after it was requested, or for as long as
    /// the window's app isn't responding (it will process the hide when it recovers).
    /// </returns>
    public bool IsHidePending(WindowId window) =>
        _hiddenAt.TryGetValue(window, out long at)
        && (Stopwatch.GetElapsedTime(at) < HideGracePeriod || WindowInspector.IsHung((nint)window.Handle));

    /// <summary>
    /// Gets a value indicating whether Deskswap asked to show this window moments ago and its app hasn't shown it yet.
    /// It must not be taken for a window its app hid, nor be shown again.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>
    /// <see langword="true"/> while the show may still be in flight: shortly after it was requested, or for as long as
    /// the window's app isn't responding.
    /// </returns>
    public bool IsShowPending(WindowId window) =>
        _shownAt.TryGetValue(window, out long at)
        && (Stopwatch.GetElapsedTime(at) < HideGracePeriod || WindowInspector.IsHung((nint)window.Handle));

    /// <summary>
    /// Gets the windows to observe besides the eligible ones: those Deskswap hid, and those it asked to show whose app
    /// may not have shown them yet (they aren't eligible until they are visible, but still belong to their desktop).
    /// </summary>
    /// <returns>The windows.</returns>
    public IReadOnlyList<WindowId> WindowsToObserve()
    {
        foreach (var landed in _shownAt.Keys.Where(w => !IsShowPending(w)).ToList())
        {
            _shownAt.Remove(landed);
        }

        return [.. _journal.Windows.Union(_shownAt.Keys)];
    }

    /// <summary>
    /// Writes the journal if <see cref="Apply"/> left it out of date. Call once the switch is done: it only removes
    /// windows that are shown again, so until then the file merely lists a few windows too many (design §8.1).
    /// </summary>
    public void SaveJournal() => _journal.Save();

    /// <summary>Gets where the time went in the last <see cref="Apply"/>, for the log (design §12).</summary>
    public ApplyCost LastCost { get; private set; } = new();

    /// <summary>Applies changes.</summary>
    /// <param name="changes">The changes from the pool.</param>
    /// <param name="layout">The current monitor layout.</param>
    /// <returns>The indicators to display.</returns>
    public IReadOnlyList<Indicator> Apply(PoolChanges changes, MonitorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(layout);

        var cost = new ApplyCost { Hidden = changes.Hide.Count, Shown = changes.Show.Count };
        long mark = Stopwatch.GetTimestamp();
        if (changes.Hide.Count > 0)
        {
            // Write-ahead: the journal is on disk before any window disappears.
            var entries = changes.Hide.Select(w => JournalEntry.For(w, WindowInspector.GetTitle((nint)w.Handle))).ToList();
            cost.TitlesMs = Lap(ref mark);
            _journal.Record(entries);
            cost.RecordMs = Lap(ref mark);

            // Record the stack, then hide bottom-most first so only the last (top-most) hide moves activation.
            var bottomMostFirst = WindowOperations.TopMostFirst(changes.Hide).Reverse().ToList();
            cost.OrderMs = Lap(ref mark);
            long now = Stopwatch.GetTimestamp();
            foreach (var window in bottomMostFirst)
            {
                _stackRank[window] = ++_nextRank;
                _hiddenAt[window] = now;
                _shownAt.Remove(window);
                WindowOperations.Hide(window);
            }

            cost.HidesMs = Lap(ref mark);
        }

        foreach (var relocation in changes.Relocations)
        {
            if (!layout.TryGet(relocation.To, out var to))
            {
                continue;
            }

            // Unknown origin: move the window from wherever it actually is, and not at all if it's already there.
            var from = relocation.From is { } known && layout.TryGet(known, out var origin)
                ? origin
                : layout.MonitorOf((nint)relocation.Window.Handle);
            if (from is not null && from != to)
            {
                WindowOperations.Relocate(relocation.Window, from, to, layout.Primary);
                cost.Relocated++;
            }
        }

        cost.RelocationsMs = Lap(ref mark);
        IReadOnlyList<WindowId> shown = [];
        if (changes.Show.Count > 0)
        {
            // Bottom-most first, so the desktop comes back stacked exactly as it was hidden. Each app shows its window
            // when it gets to it, all at once; none is waited for.
            shown = InRecordedOrder(changes.Show);
            _anchors.Show(shown);
            long now = Stopwatch.GetTimestamp();
            foreach (var window in shown)
            {
                _shownAt[window] = now;
            }

            cost.ShowsMs = Lap(ref mark);
        }

        if (changes.Focus is { } focus)
        {
            cost.Focus = ApplyFocus(focus, changes, shown);
            cost.FocusMs = Lap(ref mark);
        }

        if (changes.Show.Count > 0)
        {
            // A show already asked for lands even if Deskswap dies now: it waits in the app's own queue. The file
            // catches up in SaveJournal, after the switch.
            _journal.Forget(changes.Show, save: false);
            ForgetRanks(changes.Show);
            cost.ForgetMs = Lap(ref mark);
        }

        LastCost = cost;
        return changes.Indicators;

        static double Lap(ref long mark)
        {
            long now = Stopwatch.GetTimestamp();
            double ms = Stopwatch.GetElapsedTime(mark, now).TotalMilliseconds;
            mark = now;
            return ms;
        }
    }

    /// <summary>
    /// Shows every window Deskswap hid, on top of the others and in their recorded stacking order, and clears the
    /// journal (tray "Show all windows", pause, exit, errors).
    /// </summary>
    /// <returns>The number of windows shown.</returns>
    public int ShowAll()
    {
        var startTimes = new Dictionary<uint, long>();
        var hidden = _journal.Windows
            .Where(w => WindowInspector.IsAlive(w, startTimes) && !WindowInspector.IsVisible((nint)w.Handle))
            .ToList();
        int shown = WindowOperations.ShowStacked(InRecordedOrder(hidden));
        _journal.Clear();
        _stackRank.Clear();
        _hiddenAt.Clear();
        _shownAt.Clear();
        return shown;
    }

    /// <inheritdoc/>
    public void Dispose() => _anchors.Dispose();

    /// <summary>
    /// Gets the order <see cref="Apply"/> would stack windows in when it shows them, bottom-most first: the last one
    /// ends up in front.
    /// </summary>
    /// <param name="windows">The windows to show.</param>
    /// <returns>The windows, bottom-most first.</returns>
    public IReadOnlyList<WindowId> StackingOrder(IEnumerable<WindowId> windows) => InRecordedOrder(windows);

    /// <summary>
    /// Orders windows bottom-most first by recorded rank. Hidden windows without a rank go to the bottom; windows that
    /// are already visible (e.g. one just moved to this desktop) go to the top so they keep focus.
    /// </summary>
    private List<WindowId> InRecordedOrder(IEnumerable<WindowId> windows) =>
        [.. windows.OrderBy(w => _stackRank.TryGetValue(w, out long rank) ? rank
            : WindowInspector.IsVisible((nint)w.Handle) ? long.MaxValue
            : 0)];

    private void ForgetRanks(IEnumerable<WindowId> windows)
    {
        foreach (var window in windows)
        {
            _stackRank.Remove(window);
            _hiddenAt.Remove(window);
        }
    }

    /// <summary>
    /// Focuses the top-most window that just arrived on the monitor: with the stacking order kept, that is the
    /// window that was active when the desktop was left. Minimized windows are skipped because focusing them would
    /// not restore them.
    /// </summary>
    /// <param name="focus">The monitor to focus.</param>
    /// <param name="changes">The changes.</param>
    /// <param name="shown">The windows just asked to show, bottom-most first: they will be on top of all others.</param>
    private static FocusResult? ApplyFocus(FocusRequest focus, PoolChanges changes, IReadOnlyList<WindowId> shown)
    {
        // The shows may not have landed yet, so the order they were asked for tells which one ends up in front.
        if (TopMostNotMinimized(shown) is { } front)
        {
            return WindowOperations.Focus(front);
        }

        var candidates = new HashSet<long>(changes.Relocations.Where(r => r.To == focus.Monitor).Select(r => r.Window.Handle));
        foreach (nint window in WindowInspector.EnumerateTopLevel())
        {
            if (candidates.Contains(window) && !WindowInspector.IsMinimized(window))
            {
                return WindowOperations.Focus(window);
            }
        }

        return null;
    }

    /// <summary>Gets the last window of a bottom-most-first list that isn't minimized, if any.</summary>
    /// <param name="bottomMostFirst">The windows, bottom-most first.</param>
    /// <returns>The window handle, or <see langword="null"/>.</returns>
    private static nint? TopMostNotMinimized(IReadOnlyList<WindowId> bottomMostFirst)
    {
        for (int i = bottomMostFirst.Count - 1; i >= 0; i--)
        {
            nint handle = (nint)bottomMostFirst[i].Handle;
            if (!WindowInspector.IsMinimized(handle))
            {
                return handle;
            }
        }

        return null;
    }
}

/// <summary>Where the time went in one <see cref="ChangeApplier.Apply"/>, in ms (design §12).</summary>
public sealed class ApplyCost
{
    /// <summary>Gets or sets how many windows were hidden.</summary>
    public int Hidden { get; set; }

    /// <summary>Gets or sets how many windows were shown.</summary>
    public int Shown { get; set; }

    /// <summary>Gets or sets how many windows were moved to another monitor.</summary>
    public int Relocated { get; set; }

    /// <summary>Gets or sets the time spent reading the titles of the windows to hide, for the journal.</summary>
    public double TitlesMs { get; set; }

    /// <summary>Gets or sets the time spent writing the journal before hiding.</summary>
    public double RecordMs { get; set; }

    /// <summary>Gets or sets the time spent reading the stacking order of the windows to hide.</summary>
    public double OrderMs { get; set; }

    /// <summary>Gets or sets the time spent asking windows to hide.</summary>
    public double HidesMs { get; set; }

    /// <summary>Gets or sets the time spent moving windows to another monitor.</summary>
    public double RelocationsMs { get; set; }

    /// <summary>Gets or sets the time spent asking windows to show, in their stacking order.</summary>
    public double ShowsMs { get; set; }

    /// <summary>Gets or sets the time spent taking the shown windows off the journal (in memory).</summary>
    public double ForgetMs { get; set; }

    /// <summary>Gets or sets the time spent focusing the desktop's top-most window.</summary>
    public double FocusMs { get; set; }

    /// <summary>Gets or sets how focusing went; <see langword="null"/> if no window was focused.</summary>
    public FocusResult? Focus { get; set; }
}

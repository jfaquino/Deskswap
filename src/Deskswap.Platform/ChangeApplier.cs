using System.Diagnostics;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>
/// Applies <see cref="PoolChanges"/> to real windows in the order the safety rules require (design §8): journal,
/// hide, relocate, show, forget, focus.
/// </summary>
/// <param name="journal">The write-ahead journal of hidden windows.</param>
public sealed class ChangeApplier(HiddenWindowJournal journal)
{
    private readonly HiddenWindowJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));

    /// <summary>
    /// Stacking rank of each hidden window, recorded just before it was hidden: higher was closer to the top.
    /// Hiding changes the z-order (Windows activates and raises the next window), so it can't be read back later.
    /// </summary>
    private readonly Dictionary<WindowId, long> _stackRank = [];
    private long _nextRank;

    /// <summary>When each window was last hidden, to tell Deskswap's own hide apart from an app showing itself.</summary>
    private readonly Dictionary<WindowId, long> _hiddenAt = [];

    /// <summary>How long a hide may take to land (hide requests are asynchronous).</summary>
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

    /// <summary>Gets the windows Deskswap has hidden and not shown again.</summary>
    public IEnumerable<WindowId> HiddenWindows => _journal.Windows;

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
        if (changes.Show.Count > 0)
        {
            // Bottom-most first, so the desktop comes back stacked exactly as it was hidden.
            nint slowest = 0;
            WindowOperations.ShowStacked(InRecordedOrder(changes.Show), (window, ms) =>
            {
                if (ms > cost.SlowestShowMs)
                {
                    cost.SlowestShowMs = ms;
                    slowest = (nint)window.Handle;
                }
            });
            cost.SlowestShow = slowest == 0 ? null : WindowInspector.GetClassName(slowest);
            cost.ShowsMs = Lap(ref mark);
            _journal.Forget(changes.Show);
            ForgetRanks(changes.Show);
            cost.ForgetMs = Lap(ref mark);
        }

        if (changes.Focus is { } focus)
        {
            ApplyFocus(focus, changes);
            cost.FocusMs = Lap(ref mark);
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
        return shown;
    }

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
    private static void ApplyFocus(FocusRequest focus, PoolChanges changes)
    {
        var candidates = new HashSet<long>(changes.Show.Select(w => w.Handle));
        candidates.UnionWith(changes.Relocations.Where(r => r.To == focus.Monitor).Select(r => r.Window.Handle));

        foreach (nint window in WindowInspector.EnumerateTopLevel())
        {
            if (candidates.Contains(window) && !WindowInspector.IsMinimized(window))
            {
                WindowOperations.Focus(window);
                return;
            }
        }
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

    /// <summary>Gets or sets the time spent showing windows, in their stacking order.</summary>
    public double ShowsMs { get; set; }

    /// <summary>Gets or sets the longest any one window took to show.</summary>
    public double SlowestShowMs { get; set; }

    /// <summary>Gets or sets the window class of the window that took longest to show.</summary>
    public string? SlowestShow { get; set; }

    /// <summary>Gets or sets the time spent writing the journal after showing.</summary>
    public double ForgetMs { get; set; }

    /// <summary>Gets or sets the time spent focusing the desktop's top-most window.</summary>
    public double FocusMs { get; set; }
}

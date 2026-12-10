using System.Diagnostics;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>
/// Applies <see cref="PoolChanges"/> to real windows in the order the safety rules require (design §8): journal,
/// hide, relocate, show, focus, forget. Nothing here waits for another app (design §12): hides and shows are requests
/// each app carries out when it gets to them, and the journal is written to disk only before a hide. Shows are asked
/// for one after another, in taskbar order, so the windows' buttons come back where they were (design §9): the first
/// during <see cref="Apply"/>, the others from a thread of their own (<see cref="ShowChain"/>).
/// </summary>
/// <param name="journal">The write-ahead journal of hidden windows.</param>
public sealed class ChangeApplier(HiddenWindowJournal journal) : IDisposable
{
    private readonly HiddenWindowJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly StackingAnchors _anchors = new();
    private readonly TaskbarOrder _taskbar = new();
    private readonly AppIds _appIds = new();

    private readonly ShowChain _chain = new();

    /// <summary>
    /// The longest wait for one window to show before the next is asked for. An app this slow, or not responding,
    /// gets its button late, at the end, rather than holding up the rest of the desktop.
    /// </summary>
    public static readonly TimeSpan ShowStepLimit = TimeSpan.FromMilliseconds(50);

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

    /// <summary>Windows brought to the front while hidden (<see cref="Summon"/>) that haven't been shown yet.</summary>
    private readonly HashSet<WindowId> _summoned = [];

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
    /// Takes a window Deskswap hid that was brought to the front while still hidden, as asking for attention (design
    /// §5.4). A Store app's window keeps its taskbar button while hidden (design §7), and clicking that button does
    /// this. The window then counts as shown for a moment, so the pool follows it to its desktop like a window that
    /// shows itself, and the switch shows it in front of the rest of that desktop.
    /// </summary>
    /// <remarks>
    /// Deskswap's own hide may still be in its grace period: the window is hidden already, so it is no longer what made
    /// it look visible, and only a click or its app makes a hidden window the foreground window.
    /// </remarks>
    /// <param name="window">The window that became the foreground window.</param>
    /// <returns>
    /// <see langword="true"/> if Deskswap hid it, it is hidden, and no show of Deskswap's own is in flight for it.
    /// </returns>
    public bool Summon(WindowId window)
    {
        if (IsShowPending(window) || !_journal.Windows.Contains(window) || WindowInspector.IsVisible((nint)window.Handle))
        {
            return false;
        }

        _stackRank[window] = ++_nextRank; // In front of the rest of its desktop when it comes back.
        _hiddenAt.Remove(window);
        _shownAt[window] = Stopwatch.GetTimestamp();
        _summoned.Add(window);
        return true;
    }

    /// <summary>
    /// Gets a value indicating whether a window was brought to the front while hidden moments ago and is waiting for
    /// the switch that shows it (<see cref="Summon"/>). The user clicked its taskbar button: that is not an app showing
    /// itself again and again, so it doesn't count toward the "no ping-pong" rule (design §5.4).
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> while the summons is pending.</returns>
    public bool IsSummoned(WindowId window) => _summoned.Contains(window) && IsShowPending(window);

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
    /// Raised on the show chain's thread once a switch's last window has shown (or was given up on): call
    /// <see cref="ForgetShown"/> on the UI thread then.
    /// </summary>
    public event EventHandler<ShowSequenceResult>? ShowsCompleted
    {
        add => _chain.Completed += value;
        remove => _chain.Completed -= value;
    }

    /// <summary>Gets a value indicating whether a switch's shows are still being asked for.</summary>
    public bool IsShowing => _chain.IsActive;

    /// <summary>
    /// Follows the windows' taskbar buttons (design §9): call with every observation of the windows Deskswap follows.
    /// </summary>
    /// <param name="windows">The windows, as the pool sees them (Deskswap's own pending hides and shows applied).</param>
    /// <returns>The windows that went to the end of the taskbar's order, and why (for the log).</returns>
    public IReadOnlyList<TaskbarMove> ObserveTaskbar(IReadOnlyList<ObservedWindow> windows) => _taskbar.Observe(windows, IsShowPending);

    /// <summary>
    /// Gets or sets a value indicating whether an app with windows on both desktops of a switch keeps its taskbar button
    /// in place (design §9). On by default; off only to compare, or to diagnose.
    /// </summary>
    public bool KeepSharedButtons { get; set; } = true;

    /// <summary>Gets the app a window's taskbar button stands for (design §9).</summary>
    /// <param name="window">The window.</param>
    /// <returns>The AppUserModelID or executable path; <see langword="null"/> if unknown.</returns>
    public string? AppIdOf(WindowId window) => _appIds.Of(window);

    /// <summary>Forgets the app IDs of windows not in a set (they closed).</summary>
    /// <param name="windows">The windows still followed.</param>
    public void RetainAppIds(IReadOnlySet<WindowId> windows) => _appIds.Retain(windows);

    /// <summary>Learns the order the user sees on a taskbar, drags included (design §9).</summary>
    /// <param name="leftToRight">The windows of one taskbar, in its buttons' order.</param>
    /// <returns><see langword="true"/> if the order changed.</returns>
    public bool LearnTaskbar(IReadOnlyList<WindowId> leftToRight) => _taskbar.Learn(leftToRight);

    /// <summary>Sorts windows into the order their buttons should have, left to right (design §9).</summary>
    /// <param name="windows">The windows.</param>
    /// <returns>The windows, first button first.</returns>
    public IReadOnlyList<WindowId> TaskbarOrderOf(IEnumerable<WindowId> windows) => _taskbar.Order(windows);

    /// <summary>
    /// Takes the windows whose shows were asked for off the journal and writes it. Once asked for, a show lands even if
    /// Deskswap dies, since it waits in the app's own queue; until then a window stays in the journal.
    /// </summary>
    public void ForgetShown()
    {
        _journal.Forget(_chain.TakePosted(), save: false);
        _journal.Save();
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
        List<WindowId> shownFirst = [];
        List<WindowId>? shown = null;

        // The last switch's shows not asked for yet are asked for now, all at once, below the anchors placed for them,
        // except for the windows this switch hides again: those were never shown.
        _chain.Finish(changes.Hide);
        _journal.Forget(_chain.TakePosted(), save: false);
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

            // An app with windows on both desktops keeps its button if one of its incoming windows shows first.
            shownFirst = ShowBeforeHides(changes);
            if (shownFirst.Count > 0)
            {
                shown = InRecordedOrder(changes.Show);
                _anchors.Place(shown);
                long at = Stopwatch.GetTimestamp();
                foreach (var window in shownFirst)
                {
                    _anchors.Post(window);
                    _shownAt[window] = at;
                }

                _journal.Forget(shownFirst, save: false); // Asked for: it lands even if Deskswap dies.
                cost.ShownFirstMs = Lap(ref mark);
            }

            long now = Stopwatch.GetTimestamp();
            foreach (var window in bottomMostFirst)
            {
                _stackRank[window] = ++_nextRank;
                _hiddenAt[window] = now;
                _shownAt.Remove(window);
                _summoned.Remove(window);
                WindowOperations.Hide(window);
            }

            _taskbar.SetVisible(changes.Hide, visible: false);

            cost.HidesMs = Lap(ref mark);
        }

        // In taskbar order: each moved window gets a button at the end of the other monitor's taskbar.
        var taskbarOrder = _taskbar.Order(changes.Relocations.Select(r => r.Window));
        foreach (var relocation in changes.Relocations.OrderBy(r => IndexOf(taskbarOrder, r.Window)))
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

            _taskbar.Moved(relocation.Window, relocation.To);
        }

        cost.RelocationsMs = Lap(ref mark);
        if (changes.Show.Count > 0)
        {
            // Stacked bottom-most first, so the desktop comes back exactly as it was hidden: each window lands below its
            // own anchor, whenever its app gets to it. Asked for in taskbar order, each once the one before has shown,
            // so the buttons come back in order: the first one now, the others from the show chain's thread. No app is
            // waited for.
            if (shown is null)
            {
                shown = InRecordedOrder(changes.Show);
                _anchors.Place(shown);
            }

            long now = Stopwatch.GetTimestamp();
            foreach (var window in shown.Except(shownFirst))
            {
                _shownAt[window] = now;
            }

            _taskbar.SetVisible(shown, visible: true);

            // The window in front is focused right after its show is asked for, as it would be with all at once.
            // A window brought to the front through its taskbar button comes back as a click on a button does: restored
            // if it was minimized, and focused.
            var summoned = LastSummoned(shown);
            if (summoned is { } restore && WindowInspector.IsMinimized((nint)restore.Handle))
            {
                WindowOperations.Restore((nint)restore.Handle);
            }

            var focusAfter = changes.Focus is null ? null : summoned ?? TopMostNotMinimized(shown);
            var chained = _taskbar.Order(shown.Except(shownFirst));
            if (focusAfter is { } front && shownFirst.Contains(front))
            {
                cost.Focus = WindowOperations.Focus((nint)front.Handle);
                focusAfter = null;
            }

            cost.Focus = _chain.Start([.. chained.Select(w => (w, _anchors.AnchorOf(w)))], focusAfter, ShowStepLimit) ?? cost.Focus;
            cost.FocusDeferred = focusAfter is not null && cost.Focus is null;
            cost.ShownFirst = shownFirst;
            _journal.Forget(_chain.TakePosted(), save: false); // The file catches up in SaveJournal, after the switch.
            cost.ShowsMs = Lap(ref mark);
            ForgetRanks(changes.Show);
            cost.ForgetMs = Lap(ref mark);
        }

        if (changes.Focus is { } focus && !cost.FocusDeferred && cost.Focus is null)
        {
            cost.Focus = ApplyFocus(focus, changes);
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
        // The windows of a switch's shows not asked for yet are still hidden, and in the journal: shown here.
        _chain.Cancel();
        _chain.TakePosted();
        var startTimes = new Dictionary<uint, long>();
        var hidden = _journal.Windows
            .Where(w => WindowInspector.IsAlive(w, startTimes) && !WindowInspector.IsVisible((nint)w.Handle))
            .ToList();
        var bottomMostFirst = InRecordedOrder(hidden);
        int shown = WindowOperations.ShowStacked(bottomMostFirst);
        _taskbar.Appended(bottomMostFirst); // Shown one by one, bottom-most first: their buttons came back in that order.
        _journal.Clear();
        _stackRank.Clear();
        _hiddenAt.Clear();
        _shownAt.Clear();
        _summoned.Clear();
        return shown;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _chain.Dispose(); // Asks for any shows left first.
        _anchors.Dispose();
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

    private static int IndexOf(IReadOnlyList<WindowId> windows, WindowId window)
    {
        for (int i = 0; i < windows.Count; i++)
        {
            if (windows[i] == window)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>
    /// Chooses, per taskbar, the incoming windows to show before the hides (design §9): one per app with windows on both
    /// desktops whose button can stay where it is (<see cref="SharedButtons"/>). Windows that move to another monitor
    /// take no part.
    /// </summary>
    private List<WindowId> ShowBeforeHides(PoolChanges changes)
    {
        var moved = changes.Relocations.Select(r => r.Window).ToHashSet();
        var coming = changes.Show.Where(w => !moved.Contains(w)).ToList();
        if (coming.Count == 0 || !KeepSharedButtons)
        {
            return [];
        }

        var leaving = changes.Hide.ToHashSet();
        var result = new List<WindowId>();
        foreach (var monitor in coming.Select(_taskbar.MonitorOf).OfType<MonitorId>().Distinct())
        {
            var here = _taskbar.Order(coming.Where(w => _taskbar.MonitorOf(w) == monitor));
            result.AddRange(SharedButtons.ShowFirst([.. _taskbar.VisibleOn(monitor).Select(Describe)], leaving, [.. here.Select(Describe)]));
        }

        return result;

        TaskbarWindow Describe(WindowId window) => new(window, _appIds.Of(window), string.Empty);
    }

    private void ForgetRanks(IEnumerable<WindowId> windows)
    {
        foreach (var window in windows)
        {
            _stackRank.Remove(window);
            _hiddenAt.Remove(window);
            _summoned.Remove(window);
        }
    }

    /// <summary>Gets the top-most of the windows to show that was brought to the front while hidden, if any.</summary>
    private WindowId? LastSummoned(List<WindowId> bottomMostFirst)
    {
        for (int i = bottomMostFirst.Count - 1; i >= 0; i--)
        {
            if (_summoned.Contains(bottomMostFirst[i]))
            {
                return bottomMostFirst[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Focuses the top-most window that moved to the monitor, when the switch shows none there (a window it shows is
    /// focused right after its show is asked for instead: with the stacking order kept, the top-most one is the window
    /// that was active when the desktop was left). Minimized windows are skipped because focusing them would not
    /// restore them.
    /// </summary>
    /// <param name="focus">The monitor to focus.</param>
    /// <param name="changes">The changes.</param>
    private static FocusResult? ApplyFocus(FocusRequest focus, PoolChanges changes)
    {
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
    private static WindowId? TopMostNotMinimized(List<WindowId> bottomMostFirst)
    {
        for (int i = bottomMostFirst.Count - 1; i >= 0; i--)
        {
            if (!WindowInspector.IsMinimized((nint)bottomMostFirst[i].Handle))
            {
                return bottomMostFirst[i];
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

    /// <summary>Gets or sets how long choosing and showing the windows shown before the hides took.</summary>
    public double ShownFirstMs { get; set; }

    /// <summary>Gets or sets the windows shown before the hides, so their apps' buttons stayed in place (design §9).</summary>
    public IReadOnlyList<WindowId> ShownFirst { get; set; } = [];

    /// <summary>Gets or sets the time spent focusing the desktop's top-most window.</summary>
    public double FocusMs { get; set; }

    /// <summary>Gets or sets how focusing went; <see langword="null"/> if no window was focused (yet).</summary>
    public FocusResult? Focus { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the window to focus waits for the shows before it in taskbar order, so
    /// it is focused after the switch (see <see cref="ShowSequenceResult"/>).
    /// </summary>
    public bool FocusDeferred { get; set; }
}

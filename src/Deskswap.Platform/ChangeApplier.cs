using System.Diagnostics;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>
/// Applies <see cref="PoolChanges"/> to real windows in the order the safety rules require (design §8): journal,
/// hide, relocate, show, focus, forget. Nothing here waits for another app (design §12): hides and shows are requests
/// each app carries out when it gets to them, and the journal is written to disk only before a hide. Shows are asked
/// for one after another, in taskbar order, so the windows' buttons come back where they were (design §9): the first
/// during <see cref="Apply"/>, the others from <see cref="AdvanceShows"/>.
/// </summary>
/// <param name="journal">The write-ahead journal of hidden windows.</param>
public sealed class ChangeApplier(HiddenWindowJournal journal) : IDisposable
{
    private readonly HiddenWindowJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly StackingAnchors _anchors = new();
    private readonly TaskbarOrder _taskbar = new();

    /// <summary>The switch's shows not asked for yet, in taskbar order; <see langword="null"/> when there are none.</summary>
    private ShowSequence? _sequence;
    private long _sequenceStartedAt;
    private int _sequenceCount;
    private WindowId? _lastPosted;
    private long _lastPostedAt;
    private WindowId? _landingNoted;
    private readonly List<double> _landedMs = [];
    private double? _firstCheckMs;
    private bool _firstShownAtFirstCheck;

    /// <summary>The window to focus once its show has been asked for; <see langword="null"/> when none is waiting.</summary>
    private WindowId? _focusAfter;
    private FocusResult? _sequenceFocus;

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

    /// <summary>Gets a value indicating whether a switch's shows are still being asked for (<see cref="AdvanceShows"/>).</summary>
    public bool IsShowing => _sequence is not null;

    /// <summary>Gets how many shows have been asked for so far, to tell which call asked for one (for the log).</summary>
    public long ShowsAskedFor { get; private set; }

    /// <summary>
    /// Follows the windows' taskbar buttons (design §9): call with every observation of the windows Deskswap follows.
    /// </summary>
    /// <param name="windows">The windows, as the pool sees them (Deskswap's own pending hides and shows applied).</param>
    public void ObserveTaskbar(IReadOnlyList<ObservedWindow> windows) => _taskbar.Observe(windows, IsShowPending);

    /// <summary>
    /// Asks for the next shows of the last switch once the window before has landed, or has taken longer than
    /// <see cref="ShowStepLimit"/>. Call when a window was shown, and every few ms while <see cref="IsShowing"/>.
    /// </summary>
    /// <returns>When the last show has landed (or was given up on): how it went, for the log; otherwise <see langword="null"/>.</returns>
    public ShowSequenceResult? AdvanceShows()
    {
        if (_sequence is not null && _firstCheckMs is null)
        {
            // The first chance the caller had to follow up on the switch (for the log, design §12).
            _firstCheckMs = Stopwatch.GetElapsedTime(_sequenceStartedAt).TotalMilliseconds;
            _firstShownAtFirstCheck = _landedMs.Count > 0 || (_lastPosted is { } first && WindowInspector.IsVisible((nint)first.Handle));
        }

        return Advance();
    }

    private ShowSequenceResult? Advance()
    {
        if (_sequence is not { } sequence)
        {
            return null;
        }

        var startTimes = new Dictionary<uint, long>();
        var now = Stopwatch.GetElapsedTime(_sequenceStartedAt);
        bool HasLanded(WindowId w)
        {
            bool landed = WindowInspector.IsVisible((nint)w.Handle) || !WindowInspector.IsAlive(w, startTimes) || WindowInspector.IsHung((nint)w.Handle);
            if (landed && w == _lastPosted && _landingNoted != w)
            {
                _landingNoted = w;
                _landedMs.Add(now.TotalMilliseconds);
            }

            return landed;
        }

        while (sequence.Next(HasLanded, now) is { } next)
        {
            Post(next);
        }

        if (!sequence.IsDone || (_lastPosted is { } last && !HasLanded(last) && Stopwatch.GetElapsedTime(_lastPostedAt) < ShowStepLimit))
        {
            return null;
        }

        _sequence = null;
        _journal.Save(); // The windows shown since the switch come off the file.
        return new ShowSequenceResult(_sequenceCount, sequence.WaitedOut, Stopwatch.GetElapsedTime(_sequenceStartedAt).TotalMilliseconds, _sequenceFocus, [.. _landedMs], _firstCheckMs ?? 0, _firstShownAtFirstCheck);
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

        // The last switch's shows not asked for yet are asked for now, all at once, below the anchors placed for them,
        // except for the windows this switch hides again: those were never shown.
        FinishShows(changes.Hide);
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
            // so the buttons come back in order; the first one now, the others from AdvanceShows. No app is waited for.
            var shown = InRecordedOrder(changes.Show);
            _anchors.Place(shown);
            long now = Stopwatch.GetTimestamp();
            foreach (var window in shown)
            {
                _shownAt[window] = now;
            }

            _taskbar.SetVisible(shown, visible: true);
            _sequence = new ShowSequence(_taskbar.Order(shown), ShowStepLimit);
            _sequenceStartedAt = now;
            _sequenceCount = shown.Count;
            _sequenceFocus = null;
            _lastPosted = null;
            _landingNoted = null;
            _landedMs.Clear();
            _firstCheckMs = null;

            // The window in front is focused right after its show is asked for, as it would be with all at once.
            _focusAfter = changes.Focus is not null ? TopMostNotMinimized(shown) : null;
            if (_focusAfter is not null)
            {
                cost.FocusDeferred = true;
            }

            Advance();
            cost.ShowsMs = Lap(ref mark);
            if (_focusAfter is null && _sequenceFocus is { } focused && cost.FocusDeferred)
            {
                cost.Focus = focused; // The window in front was the first button: focused already.
                cost.FocusDeferred = false;
                _sequenceFocus = null;
            }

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
        _sequence = null;
        _focusAfter = null;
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
        return shown;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        FinishShows([]);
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
    /// Asks a window of the switch's shows to show, below its anchor, then focuses it if it is the one to focus. Once
    /// asked for, a show lands even if Deskswap dies, since it waits in the app's own queue, so the window comes off
    /// the journal (in memory; the file catches up after the switch).
    /// </summary>
    private void Post(WindowId window)
    {
        _anchors.Post(window);
        ShowsAskedFor++;
        _lastPosted = window;
        _lastPostedAt = Stopwatch.GetTimestamp();
        _journal.Forget([window], save: false);
        if (_focusAfter == window)
        {
            _focusAfter = null;
            _sequenceFocus = WindowOperations.Focus((nint)window.Handle);
        }
    }

    /// <summary>
    /// Asks for the last switch's remaining shows all at once, except for windows hidden again since (those stay
    /// hidden, and in the journal).
    /// </summary>
    private void FinishShows(IEnumerable<WindowId> except)
    {
        if (_sequence is not { } sequence)
        {
            return;
        }

        sequence.Remove(except);
        foreach (var window in sequence.TakeRest())
        {
            Post(window);
        }

        _sequence = null;
        _focusAfter = null;
    }

    private void ForgetRanks(IEnumerable<WindowId> windows)
    {
        foreach (var window in windows)
        {
            _stackRank.Remove(window);
            _hiddenAt.Remove(window);
        }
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

/// <summary>How a switch's shows went, asked for one after another in taskbar order (design §9, §12).</summary>
/// <param name="Windows">How many windows were shown.</param>
/// <param name="WaitedOut">How many were asked for before the one before them had shown (it took over the limit).</param>
/// <param name="LandedMs">When the last one had shown (or was given up on), in ms after the switch.</param>
/// <param name="Focus">How focusing went, when the window to focus waited for others; otherwise <see langword="null"/>.</param>
/// <param name="EachLandedMs">When each window was seen shown, in ms after the switch, in the order they were asked for.</param>
/// <param name="FirstCheckMs">When <see cref="ChangeApplier.AdvanceShows"/> was first called after the switch, in ms after it.</param>
/// <param name="FirstShownAtFirstCheck">Whether the first window had already shown by then.</param>
public sealed record ShowSequenceResult(
    int Windows, int WaitedOut, double LandedMs, FocusResult? Focus, IReadOnlyList<double> EachLandedMs, double FirstCheckMs, bool FirstShownAtFirstCheck);

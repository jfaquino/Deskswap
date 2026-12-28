namespace Deskswap.Core;

/// <summary>Where a restored window goes (m4-plan §2.1.3). <see cref="DesktopPool.Reconcile"/> applies it.</summary>
/// <param name="Window">The window.</param>
/// <param name="Entry">
/// The saved window it is matched to; <see langword="null"/> if it lost its match, and goes back to where it opened.
/// </param>
/// <param name="OpenedOn">The monitor it opened on.</param>
public sealed record RestorePlacement(WindowId Window, RestoreEntry? Entry, MonitorId OpenedOn);

/// <summary>An app the user just opened, whose windows all went to hidden desktops: its monitor shows the window's desktop.</summary>
/// <param name="Window">The window the user got.</param>
/// <param name="Monitor">The monitor it opened on.</param>
public sealed record RestoreLaunch(WindowId Window, MonitorId Monitor);

/// <summary>What a restore asks of one <see cref="DesktopPool.Reconcile"/>.</summary>
/// <param name="Placements">The windows to place.</param>
/// <param name="Launch">The app to follow to its desktop, if any.</param>
public sealed record RestoreStep(IReadOnlyList<RestorePlacement> Placements, RestoreLaunch? Launch = null)
{
    /// <summary>Gets a step that asks for nothing.</summary>
    public static RestoreStep None { get; } = new([]);
}

/// <summary>
/// Puts the windows of a layout saved before a reboot back as their apps open them (design §5.3, m4-plan §2.1). The
/// <see cref="RestoreMatcher"/> says which saved window each one is; this decides when a restore runs, remembers where
/// each window opened, and tells an app the user just opened from one Windows reopened.
/// <para><b>An app the user just opened</b> (<see cref="RestoreLaunch"/>) would seem to do nothing if all its windows went
/// to hidden desktops, so the monitor it opened on shows the desktop of the window in front. After the restore period
/// only the user opens apps, so being in front is enough. During it, Windows and startup apps open windows in front
/// too, and following those would change what the monitors showed: there the user must have clicked or pressed Enter at
/// most <see cref="LaunchTime"/> before the window appeared.</para>
/// <para><b>Windows that show themselves again</b> while they load aren't followed to their desktop meanwhile
/// (<see cref="NotToFollow"/>), unless the user opened the app or has clicked since.</para>
/// Times are on any clock that only goes forward, such as the time since boot. Deterministic. Not thread-safe.
/// </summary>
public sealed class LayoutRestore
{
    private readonly RestoreMatcher _matcher;
    private readonly Dictionary<WindowId, Opened> _open = [];
    private (WindowId Window, TimeSpan Since)? _launch;
    private TimeSpan? _lastPress;
    private bool _started;
    private int? _reported;

    private LayoutRestore(RestoreMatcher matcher) => _matcher = matcher;

    /// <summary>Gets how long before a window appears a click or Enter may have opened it.</summary>
    public static TimeSpan LaunchTime { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets how long to wait for another window of an app the user opened when one of its saved windows is on a desktop
    /// on screen: if that one comes, nothing needs to switch.
    /// </summary>
    public static TimeSpan LaunchWait { get; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets how soon after a click a window coming to the front was chosen by it.</summary>
    public static TimeSpan ClickTime { get; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the number of saved windows that can be recognized.</summary>
    public int Total => _matcher.Summarize().Total;

    /// <summary>Gets when the restore period ends. Apps opened later for the first time are still restored after it.</summary>
    public TimeSpan PeriodEndsAt => _matcher.RestorePeriodEndsAt;

    /// <summary>Gets a value indicating whether nothing can be restored any more: drop this object.</summary>
    public bool IsFinished => _matcher.IsFinished;

    /// <summary>
    /// Starts a restore if there is something to restore: the setting is on and the layout was saved in another boot or
    /// sign-in. After a restart of Deskswap alone, windows are matched by their id, which is exact (m4-plan Q9).
    /// </summary>
    /// <param name="saved">The saved layout, if any.</param>
    /// <param name="session">The current boot and sign-in.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The restore, or <see langword="null"/> if none is needed.</returns>
    public static LayoutRestore? Start(PoolSnapshot? saved, SessionStamp session, DeskswapSettings settings, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(settings);
        if (saved is null || !settings.RestoreWindows || session.IsSameSession(saved.TakenIn))
        {
            return null;
        }

        var restore = new LayoutRestore(new RestoreMatcher(saved, settings.RestorePeriod, now));
        return restore.Total == 0 ? null : restore;
    }

    /// <summary>
    /// Notes a click or Enter as it happens. Clicking a restored window is the user choosing it: it stays where it is.
    /// </summary>
    /// <param name="clickedOn">The window clicked, if it was a click on one.</param>
    /// <param name="now">The current time.</param>
    public void NotePress(WindowId? clickedOn, TimeSpan now)
    {
        _lastPress = now;
        if (clickedOn is { } window && _open.ContainsKey(window))
        {
            NoteUserAction(window);
        }
    }

    /// <summary>
    /// Notes that a window came to the front. If it was open before a click a moment ago, that click chose it (its taskbar
    /// button). One that opened after the click was opened by it, which says nothing about where it belongs.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="now">The current time.</param>
    public void NoteForeground(WindowId window, TimeSpan now)
    {
        if (_lastPress is { } press && now - press <= ClickTime && _open.TryGetValue(window, out var opened) && opened.At < press)
        {
            NoteUserAction(window);
        }
    }

    /// <summary>
    /// Gets a value indicating whether <see cref="NotePress"/> matters now: during the restore period, and while a window is
    /// new. The app reads the mouse and Enter only then.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> to follow presses.</returns>
    public bool WantsPresses(TimeSpan now) => now < PeriodEndsAt || _open.Values.Any(o => IsNew(o, now));

    /// <summary>Notes that the user moved, pinned or unpinned a window, or chose it: the restore doesn't move it any more.</summary>
    /// <param name="window">The window.</param>
    public void NoteUserAction(WindowId window) => _matcher.NoteUserAction(window);

    /// <summary>Notes that the user switched desktops: apps opened before that aren't followed to theirs.</summary>
    public void NoteUserSwitched()
    {
        _launch = null;
        foreach (var opened in _open.Values)
        {
            opened.IsLaunched = false;
        }
    }

    /// <summary>Sends the saved windows of a removed desktop where its windows went.</summary>
    /// <param name="removed">The removed desktop.</param>
    /// <param name="replacement">The desktop its windows moved to.</param>
    public void NoteDesktopRemoved(DesktopId removed, DesktopId replacement) => _matcher.NoteDesktopRemoved(removed, replacement);

    /// <summary>Decides what to do with the windows open now. Call it before every <see cref="DesktopPool.Reconcile"/> and pass it the result.</summary>
    /// <param name="observed">Every window Deskswap manages, hidden ones too, as they are passed to the pool.</param>
    /// <param name="identify">Tells what a window is, and whether its app is known yet (<see cref="RestoreWindow.IsAppKnown"/>).</param>
    /// <param name="pool">The pool, before this reconcile.</param>
    /// <param name="mode">How the pool is reconciled. An app the user opened is only followed in <see cref="ReconcileMode.FollowActivation"/>.</param>
    /// <param name="foreground">The window in front, if known.</param>
    /// <param name="now">The current time.</param>
    /// <returns>What the pool must do.</returns>
    public RestoreStep Next(
        IReadOnlyList<ObservedWindow> observed,
        Func<WindowId, (WindowFingerprint Fingerprint, bool IsAppKnown)> identify,
        DesktopPool pool,
        ReconcileMode mode,
        WindowId? foreground,
        TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(observed);
        ArgumentNullException.ThrowIfNull(identify);
        ArgumentNullException.ThrowIfNull(pool);
        var windows = new List<RestoreWindow>(observed.Count);
        foreach (var window in observed)
        {
            var (fingerprint, isAppKnown) = identify(window.Id);
            windows.Add(new RestoreWindow(window.Id, fingerprint, isAppKnown));
            if (!_open.TryGetValue(window.Id, out var opened))
            {
                // Windows open already when Deskswap starts weren't opened just now.
                bool launched = _started && (now >= PeriodEndsAt || (_lastPress is { } press && now - press <= LaunchTime));
                _open.Add(window.Id, opened = new Opened(window.Monitor, now, launched));
            }

            opened.IsAppKnown = isAppKnown;
            if (mode == ReconcileMode.FollowActivation && window.IsVisible && IsOnAnotherMonitor(window, pool))
            {
                NoteUserAction(window.Id); // Moved there: it joins the desktop shown there (design §3.4).
            }
        }

        _started = true;
        var present = observed.Select(w => w.Id).ToHashSet();
        foreach (var closed in _open.Keys.Where(w => !present.Contains(w)).ToList())
        {
            _open.Remove(closed);
        }

        var placements = new List<RestorePlacement>();
        foreach (var match in _matcher.Update(windows, now))
        {
            var opened = _open[match.Window];
            opened.Entry = match.Entry;
            placements.Add(new RestorePlacement(match.Window, match.Entry, opened.On));
        }

        var launch = DecideLaunch(pool, mode, foreground, now);
        return placements.Count == 0 && launch is null ? RestoreStep.None : new RestoreStep(placements, launch);
    }

    /// <summary>
    /// Gets the restored windows that showing themselves again must not switch a monitor to their desktop: they are still
    /// loading, and nobody asked for them. Pass them to <see cref="DesktopPool.Reconcile"/> as windows that may not activate.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The windows.</returns>
    public IReadOnlySet<WindowId> NotToFollow(TimeSpan now) =>
        _open.Where(o => o.Value.Entry is not null && !o.Value.IsLaunched && IsNew(o.Value, now) && !(_lastPress > o.Value.At))
            .Select(o => o.Key)
            .ToHashSet();

    /// <summary>Gets a value indicating whether a change of a window's title may change its match, so it is worth another pass.</summary>
    /// <param name="handle">The window's handle.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> for a window that appeared moments ago.</returns>
    public bool FollowsTitle(long handle, TimeSpan now) => _open.Any(o => o.Key.Handle == handle && IsNew(o.Value, now));

    /// <summary>
    /// Gets a value indicating whether to look again in a moment even if nothing happens: a Store app isn't known yet, or an
    /// app the user opened may still get a window on a desktop on screen.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> to look again soon.</returns>
    public bool IsWaiting(TimeSpan now) =>
        _launch is not null || _open.Values.Any(o => !o.IsAppKnown && now <= o.At + RestoreMatcher.AppWait + RestoreMatcher.AppWait);

    /// <summary>Adds the saved windows that haven't come back to a layout about to be saved, so a second reboot loses none.</summary>
    /// <param name="current">The layout now.</param>
    /// <returns>The layout to save.</returns>
    public PoolSnapshot KeepUnused(PoolSnapshot current) => _matcher.KeepUnused(current);

    /// <summary>
    /// Gets how the restore went, for the log: once when the restore period ends, and once more at the end if apps opened
    /// later were restored too.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The summary, or <see langword="null"/> if there is nothing new to report.</returns>
    public RestoreSummary? TakeReport(TimeSpan now)
    {
        if (now < PeriodEndsAt || (_reported is not null && !IsFinished))
        {
            return null;
        }

        var summary = Summarize();
        if (_reported == summary.Restored)
        {
            return null;
        }

        _reported = summary.Restored;
        return summary;
    }

    /// <summary>Counts what was restored so far.</summary>
    /// <returns>The summary.</returns>
    public RestoreSummary Summarize() => _matcher.Summarize();

    /// <summary>Counts the restored windows that are hidden because the monitor that showed their desktop isn't connected (m4-plan §2.1.4).</summary>
    /// <param name="pool">The pool.</param>
    /// <returns>The number of windows.</returns>
    public int CountWaitingForMonitor(DesktopPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        var waiting = pool.GetDesktops()
            .Where(d => d.ShownOn is null && d.LastMonitor is { } last && !pool.Monitors.Contains(last))
            .SelectMany(d => d.Windows)
            .ToHashSet();
        return _open.Count(o => o.Value.Entry is not null && waiting.Contains(o.Key));
    }

    private static bool IsNew(Opened opened, TimeSpan now) => now < opened.At + RestoreMatcher.ProvisionalTime;

    private static bool IsOnAnotherMonitor(ObservedWindow window, DesktopPool pool) =>
        pool.TryGetDesktopOf(window.Id, out var desktop) && pool.GetMonitorShowing(desktop) is { } home && home != window.Monitor;

    private static bool IsOnScreen(RestoreEntry entry, DesktopPool pool) =>
        entry.Desktop is not { } desktop || pool.GetMonitorShowing(desktop) is not null;

    private static bool IsSameApp(RestoreEntry a, RestoreEntry b) =>
        RestoreIdentity.Comparer.Equals(RestoreIdentity.AppKey(a.Fingerprint), RestoreIdentity.AppKey(b.Fingerprint));

    private RestoreLaunch? DecideLaunch(DesktopPool pool, ReconcileMode mode, WindowId? foreground, TimeSpan now)
    {
        if (mode != ReconcileMode.FollowActivation)
        {
            _launch = null;
            return null;
        }

        if (foreground is { } front && _launch?.Window != front && _open.TryGetValue(front, out var inFront)
            && inFront.IsLaunched && IsNew(inFront, now) && inFront.Entry is { } its && !IsOnScreen(its, pool))
        {
            _launch = (front, now);
        }

        if (_launch is not { } launch)
        {
            return null;
        }

        if (!_open.TryGetValue(launch.Window, out var opened) || opened.Entry is not { } entry
            || _open.Values.Any(o => o.Entry is { } other && IsSameApp(other, entry) && IsOnScreen(other, pool)))
        {
            _launch = null; // Closed, or one of the app's windows is on screen.
            return null;
        }

        if (now - launch.Since < LaunchWait && _matcher.Unused.Any(e => IsSameApp(e, entry) && IsOnScreen(e, pool)))
        {
            return null; // The app may still open a window that belongs on screen.
        }

        _launch = null;
        return new RestoreLaunch(launch.Window, opened.On);
    }

    /// <summary>An open window: where and when it appeared, and the saved window it is.</summary>
    private sealed class Opened(MonitorId on, TimeSpan at, bool isLaunched)
    {
        public MonitorId On { get; } = on;

        public TimeSpan At { get; } = at;

        /// <summary>Whether the user seems to have opened it.</summary>
        public bool IsLaunched { get; set; } = isLaunched;

        public bool IsAppKnown { get; set; }

        public RestoreEntry? Entry { get; set; }
    }
}

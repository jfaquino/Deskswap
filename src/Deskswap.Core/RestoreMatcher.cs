namespace Deskswap.Core;

/// <summary>
/// Recognizes the windows of a layout saved before a reboot as their apps open them again (design §5.3, m4-plan §2.1),
/// one-to-one: same app, then the best title. It owns the saved windows (<see cref="RestoreEntry"/>) that haven't come
/// back, and adds them to the layouts saved meanwhile (<see cref="KeepUnused"/>), so a second reboot in the middle of a
/// restore loses none.
/// <para><b>When an app's windows are matched:</b> during the restore period, and for <see cref="FirstLaunchPeriod"/>
/// from the app's first window if that comes within <see cref="FirstLaunchWindow"/> of the start. Then nothing more is
/// matched for the app, its matches are final and its unused entries expire.</para>
/// <para><b>Provisional matches:</b> titles settle after a window appears, so for <see cref="ProvisionalTime"/> after
/// it does, a window may trade its entry within its app: whenever one of the app's windows appears, closes or changes its
/// title, all its provisional windows are assigned again together. A window the user acted on
/// (<see cref="NoteUserAction"/>) never moves again. An exact title doesn't end this: "New Tab" may be the exact title
/// of a saved window and of every new one.</para>
/// <para><b>Order of preference</b> (the best pair of window and entry first, then the best of the rest):
/// the same title; the same class; the same app id to the letter (not another version's path); the words in common, in
/// tenths, without those all the app's titles share; the entry the window already has; the entry's order; the window that
/// appeared first (in one update: the first in the list). The entries' order is: desktops a monitor showed, in the
/// monitors' order; the other desktops by number; pinned windows; and as saved within a desktop. So identical titles
/// always end the same way, and never trade.</para>
/// <para><b>Time</b> is passed in: any clock that only goes forward, such as the time since boot. Not the time of day,
/// which Windows may correct by hours just after a boot. Nothing happens between calls: a deadline takes effect at the
/// next <see cref="Update"/>. While windows aren't managed (paused by the user, or the session is ending) don't call
/// it. That time still counts: no deadline moves. Until the next update nothing expires either, so layouts saved meanwhile
/// keep every unused entry. At that update, the windows opened meanwhile are new, so an app opened during the pause gets
/// its first-launch period from there; a match older than <see cref="ProvisionalTime"/> has become final.</para>
/// Deterministic. Not thread-safe.
/// </summary>
public sealed class RestoreMatcher
{
    private readonly Dictionary<string, App> _apps = new(RestoreIdentity.Comparer);
    private readonly List<Slot> _slots = [];
    private readonly Dictionary<WindowId, Tracked> _windows = [];
    private readonly HashSet<WindowId> _touched = [];
    private readonly TimeSpan _launchesEndAt;
    private int _nextOrder;

    /// <summary>Starts a restore. Only for a layout saved in another session (<see cref="SessionStamp.IsSameSession"/>).</summary>
    /// <param name="saved">
    /// The saved layout. Windows without a fingerprint, or whose desktop isn't in it, can't be restored and are left out.
    /// </param>
    /// <param name="restorePeriod">How long every new window is matched (<see cref="DeskswapSettings.RestorePeriod"/>).</param>
    /// <param name="now">The current time, on the clock used for every call.</param>
    /// <exception cref="ArgumentOutOfRangeException">The period is negative.</exception>
    public RestoreMatcher(PoolSnapshot saved, TimeSpan restorePeriod, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentOutOfRangeException.ThrowIfLessThan(restorePeriod, TimeSpan.Zero);
        RestorePeriodEndsAt = now + restorePeriod;
        _launchesEndAt = now + FirstLaunchWindow;

        foreach (var entry in InOrder(saved))
        {
            if (RestoreIdentity.AppKey(entry.Fingerprint) is not { } key)
            {
                continue;
            }

            if (!_apps.TryGetValue(key, out var app))
            {
                _apps.Add(key, app = new App { OnlySameTitle = RestoreIdentity.IsFrameHost(key) });
            }

            var slot = new Slot(entry, app, _slots.Count);
            app.Slots.Add(slot);
            _slots.Add(slot);
        }
    }

    /// <summary>Gets how long after a window appears its match may still change.</summary>
    public static TimeSpan ProvisionalTime { get; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets how long an app's windows are matched from its first one, whenever it was opened (m4-plan Q2).</summary>
    public static TimeSpan FirstLaunchPeriod { get; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets how long after the start an app's first launch still counts.</summary>
    public static TimeSpan FirstLaunchWindow { get; } = TimeSpan.FromMinutes(30);

    /// <summary>Gets how long to wait for a Store frame's app before taking the app id it has.</summary>
    public static TimeSpan AppWait { get; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets when the restore period ends, on the caller's clock. Apps not opened yet are still matched after it.</summary>
    public TimeSpan RestorePeriodEndsAt { get; }

    /// <summary>
    /// Gets a value indicating whether nothing can be matched any more, as of the last <see cref="Update"/>. The matcher
    /// can then be dropped: it has no unused entries left.
    /// </summary>
    public bool IsFinished => _apps.Values.All(a => a.IsOver);

    /// <summary>Gets the entries no window has, which may still come back, as of the last <see cref="Update"/>.</summary>
    public IReadOnlyList<RestoreEntry> Unused => [.. _slots.Where(s => s.IsUnused && !s.App.IsOver).Select(s => s.Entry)];

    /// <summary>
    /// Matches the windows open now. Call it in every pass over the windows, also when none appeared: it notices the ones
    /// that opened, closed or changed title since the last call, and the periods that ended. Cheap when nothing changed.
    /// </summary>
    /// <param name="windows">
    /// Every open window Deskswap manages, hidden ones too. A window left out counts as closed: if it was matched, its app
    /// is still being matched and the user hadn't acted on it, its entry is free again (a splash screen, or an app that
    /// restarted itself).
    /// </param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The windows whose match changed, in the order they appeared. A window that isn't listed stays where it is: matched
    /// as before, or, if it never was, where it goes by default.
    /// </returns>
    public IReadOnlyList<RestoreMatch> Update(IReadOnlyCollection<RestoreWindow> windows, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var changed = new HashSet<App>();
        ForgetClosed(windows, now, changed);
        foreach (var window in windows)
        {
            Follow(window, now, changed);
        }

        foreach (var app in _apps.Values)
        {
            app.IsOver = !IsMatching(app, now) && (app.FirstSeenAt is not null || now >= _launchesEndAt);
        }

        foreach (var app in changed.Where(a => IsMatching(a, now)))
        {
            Assign(app, now);
        }

        var matches = new List<RestoreMatch>();
        foreach (var window in _windows.Values.Where(w => w.Slot != w.Reported).OrderBy(w => w.Order))
        {
            window.Reported = window.Slot;
            matches.Add(new RestoreMatch(window.Id, window.Slot?.Entry));
        }

        return matches;
    }

    /// <summary>
    /// Notes that the user acted on a window: moved it to another desktop or monitor, pinned or unpinned it, or clicked it.
    /// It keeps the match it has, or none, for good.
    /// </summary>
    /// <param name="window">The window. If it hasn't been in an update yet, it must be in the next one.</param>
    public void NoteUserAction(WindowId window) => _touched.Add(window);

    /// <summary>Sends the entries of a removed desktop where its windows went, so they aren't matched to a desktop that is gone.</summary>
    /// <param name="removed">The removed desktop.</param>
    /// <param name="replacement">The desktop its windows moved to.</param>
    public void NoteDesktopRemoved(DesktopId removed, DesktopId replacement)
    {
        foreach (var slot in _slots.Where(s => s.Entry.Desktop == removed))
        {
            slot.Entry = slot.Entry with { Desktop = replacement };
        }
    }

    /// <summary>
    /// Adds the unused entries to a layout about to be saved, as the windows and pins they were, so they survive another
    /// reboot before their apps open. They leave the layout once matched or expired.
    /// </summary>
    /// <param name="current">The layout now.</param>
    /// <returns>The layout to save; <paramref name="current"/> itself if there is nothing to add.</returns>
    public PoolSnapshot KeepUnused(PoolSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var desktops = current.Desktops.Select(d => d.Id).ToHashSet();
        HashSet<WindowId> present = [.. current.Windows.Select(w => w.Window), .. (current.Pinned ?? []).Select(p => p.Window)];
        var kept = Unused.Where(e => !present.Contains(e.SavedAs) && (e.Desktop is not { } d || desktops.Contains(d))).ToList();
        return kept.Count == 0 ? current : current with
        {
            Windows = [.. current.Windows, .. kept.Where(e => !e.IsPinned).Select(e => new WindowAssignment(e.SavedAs, e.Desktop!.Value, e.Fingerprint))],
            Pinned = [.. current.Pinned ?? [], .. kept.Where(e => e.IsPinned).Select(e => new PinnedWindow(e.SavedAs, e.Fingerprint))],
        };
    }

    /// <summary>Counts what was restored so far, for the log.</summary>
    /// <returns>The summary.</returns>
    public RestoreSummary Summarize() => new(
        _slots.Count(s => !s.IsUnused && s.IsByTitle),
        _slots.Count(s => !s.IsUnused && !s.IsByTitle),
        [.. _slots.Where(s => s.IsUnused).Select(s => s.Entry)]);

    /// <summary>The saved windows that can be recognized, in the order that decides ties.</summary>
    private static IEnumerable<RestoreEntry> InOrder(PoolSnapshot saved)
    {
        var numbers = new Dictionary<DesktopId, int>();
        foreach (var desktop in saved.Desktops)
        {
            numbers.TryAdd(desktop.Id, numbers.Count);
        }

        var shown = new Dictionary<DesktopId, int>();
        foreach (var monitor in saved.Monitors)
        {
            shown.TryAdd(monitor.Desktop, shown.Count);
        }

        var windows = saved.Windows
            .Where(w => w.Fingerprint is not null && numbers.ContainsKey(w.Desktop))
            .OrderBy(w => shown.GetValueOrDefault(w.Desktop, int.MaxValue))
            .ThenBy(w => numbers[w.Desktop])
            .Select(w => new RestoreEntry(w.Window, w.Desktop, w.Fingerprint!));
        var pinned = (saved.Pinned ?? [])
            .Where(p => p.Fingerprint is not null)
            .Select(p => new RestoreEntry(p.Window, null, p.Fingerprint!));
        return windows.Concat(pinned).DistinctBy(e => e.SavedAs);
    }

    private bool IsMatching(App app, TimeSpan now) =>
        now < RestorePeriodEndsAt
        || (app.FirstSeenAt is { } first && first < _launchesEndAt && now < first + FirstLaunchPeriod);

    private bool IsProvisional(Tracked window, TimeSpan now) =>
        now < window.SeenAt + ProvisionalTime && !_touched.Contains(window.Id);

    private void ForgetClosed(IReadOnlyCollection<RestoreWindow> windows, TimeSpan now, HashSet<App> changed)
    {
        var open = windows.Select(w => w.Id).ToHashSet();
        foreach (var closed in _windows.Values.Where(w => !open.Contains(w.Id)).ToList())
        {
            _windows.Remove(closed.Id);
            if (closed.Slot is { } slot && !_touched.Contains(closed.Id) && IsMatching(slot.App, now))
            {
                slot.Holder = null;
                changed.Add(slot.App);
            }
        }

        _touched.IntersectWith(open);
    }

    /// <summary>Notes a new window, or what changed in one already followed.</summary>
    private void Follow(RestoreWindow window, TimeSpan now, HashSet<App> changed)
    {
        if (!_windows.TryGetValue(window.Id, out var tracked))
        {
            _windows.Add(window.Id, tracked = new Tracked(window.Id, now, _nextOrder++));
        }

        var app = window.IsAppKnown || now >= tracked.SeenAt + AppWait ? AppOf(window.Fingerprint) : null;
        if (app is not null)
        {
            app.FirstSeenAt ??= now;
        }

        bool unchanged = app == tracked.App && Identity(window.Fingerprint) == Identity(tracked.Fingerprint);
        if (unchanged || !IsProvisional(tracked, now) || (tracked.App is { } current && !IsMatching(current, now)))
        {
            return;
        }

        if (tracked.App != app && tracked.Slot is { } slot)
        {
            slot.Holder = null; // It turned out to be another app's window.
            tracked.Slot = null;
            changed.Add(slot.App);
        }

        tracked.App = app;
        tracked.Fingerprint = window.Fingerprint;
        if (app is not null)
        {
            changed.Add(app);
        }
    }

    /// <summary>What a window is matched by. Its monitor and placement change without meaning anything here.</summary>
    private static (string? AppId, string? Class, string? Title) Identity(WindowFingerprint? fingerprint) =>
        fingerprint is null ? default : (RestoreIdentity.AppId(fingerprint), fingerprint.WindowClass, fingerprint.Title);

    private App? AppOf(WindowFingerprint fingerprint) =>
        RestoreIdentity.AppKey(fingerprint) is { } key ? _apps.GetValueOrDefault(key) : null;

    /// <summary>Assigns an app's provisional windows to the entries that are free or that they have, best pair first.</summary>
    private void Assign(App app, TimeSpan now)
    {
        var windows = _windows.Values.Where(w => w.App == app && IsProvisional(w, now)).ToList();
        var slots = app.Slots.Where(s => s.Holder is null || windows.Contains(s.Holder)).ToList();
        var shared = RestoreTitles.Shared(app.Slots.Select(s => s.Entry.Fingerprint.Title), windows.Select(w => w.Fingerprint?.Title));
        var words = windows.ToDictionary(w => w, w => RestoreTitles.Words(w.Fingerprint?.Title));
        var pairs = windows.Where(app.MayHave)
            .SelectMany(w => slots.Select(s => Pair.Of(w, s, words[w], shared)))
            .Where(p => p.SameTitle || !app.OnlySameTitle)
            .OrderByDescending(p => p.SameTitle)
            .ThenByDescending(p => p.SameClass)
            .ThenByDescending(p => p.SameAppId)
            .ThenByDescending(p => p.Overlap)
            .ThenByDescending(p => p.IsCurrent)
            .ThenBy(p => p.Slot.Order)
            .ThenBy(p => p.Window.Order)
            .ToList();

        foreach (var window in windows)
        {
            window.Slot = null;
        }

        foreach (var slot in slots)
        {
            slot.Holder = null;
        }

        foreach (var pair in pairs.Where(p => p.Window.Slot is null && p.Slot.Holder is null))
        {
            pair.Window.Slot = pair.Slot;
            pair.Slot.Holder = pair.Window;
            pair.Slot.IsByTitle = pair.SameTitle || pair.Overlap > 0;
        }
    }

    /// <summary>An app with saved windows.</summary>
    private sealed class App
    {
        public List<Slot> Slots { get; } = [];

        /// <summary>When its first window appeared: later launches aren't restored.</summary>
        public TimeSpan? FirstSeenAt { get; set; }

        /// <summary>Whether nothing is matched for it any more, so its unused entries have expired.</summary>
        public bool IsOver { get; set; }

        /// <summary>Whether the id stands for several apps, so only an identical title tells it is the same window.</summary>
        public bool OnlySameTitle { get; init; }

        /// <summary>
        /// Whether a window can be one of the saved ones at all: not if they all have a class and none has the window's.
        /// Otherwise the class is only a preference.
        /// </summary>
        public bool MayHave(Tracked window) => Slots.Exists(s => Pair.IsSameClass(window, s));
    }

    /// <summary>An entry and the window that has it. A window that closed or isn't provisional any more keeps it used.</summary>
    private sealed class Slot(RestoreEntry entry, App app, int order)
    {
        public RestoreEntry Entry { get; set; } = entry;

        public App App { get; } = app;

        public int Order { get; } = order;

        /// <summary>The saved class as <see cref="WindowClasses.Normalize"/> writes it today: an older version may have saved more.</summary>
        public string? WindowClass { get; } = entry.Fingerprint.WindowClass is { Length: > 0 } saved ? WindowClasses.Normalize(saved) : null;

        public HashSet<string> Words { get; } = RestoreTitles.Words(entry.Fingerprint.Title);

        public Tracked? Holder { get; set; }

        public bool IsByTitle { get; set; }

        public bool IsUnused => Holder is null;
    }

    /// <summary>An open window.</summary>
    private sealed class Tracked(WindowId id, TimeSpan seenAt, int order)
    {
        public WindowId Id { get; } = id;

        public TimeSpan SeenAt { get; } = seenAt;

        public int Order { get; } = order;

        /// <summary>Its app, if known and it has saved windows.</summary>
        public App? App { get; set; }

        public WindowFingerprint? Fingerprint { get; set; }

        public Slot? Slot { get; set; }

        /// <summary>The entry the caller was last told it has.</summary>
        public Slot? Reported { get; set; }
    }

    /// <summary>How well a window fits an entry of its app.</summary>
    private readonly record struct Pair(Tracked Window, Slot Slot, bool SameTitle, bool SameClass, bool SameAppId, int Overlap, bool IsCurrent)
    {
        public static Pair Of(Tracked window, Slot slot, HashSet<string> words, HashSet<string> shared)
        {
            var fingerprint = window.Fingerprint!;
            var saved = slot.Entry.Fingerprint;
            return new Pair(
                window,
                slot,
                !string.IsNullOrEmpty(saved.Title) && string.Equals(saved.Title, fingerprint.Title, StringComparison.Ordinal),
                IsSameClass(window, slot),
                RestoreIdentity.Comparer.Equals(RestoreIdentity.AppId(fingerprint), RestoreIdentity.AppId(saved)),
                RestoreTitles.Overlap(words, slot.Words, shared),
                slot.Holder == window);
        }

        /// <summary>Whether the classes are the same, or one of them isn't known.</summary>
        public static bool IsSameClass(Tracked window, Slot slot) =>
            window.Fingerprint?.WindowClass is not { Length: > 0 } open
            || slot.WindowClass is null
            || string.Equals(slot.WindowClass, WindowClasses.Normalize(open), StringComparison.Ordinal);
    }
}

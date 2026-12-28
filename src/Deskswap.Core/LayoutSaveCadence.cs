namespace Deskswap.Core;

/// <summary>What changed between two layout snapshots.</summary>
public enum LayoutChange
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>
    /// Only what identifies the windows: a title (the active tab), where a window is, or how it is shown. The pool
    /// is the same.
    /// </summary>
    IdentityOnly,

    /// <summary>The pool: its desktops, which monitor shows which, which window is on which desktop, or the pins.</summary>
    Pool,
}

/// <summary>
/// Decides when the layout is written (m4-plan §2.7, design §10). A browser's title changes with every tab switch, so
/// writing every change would rewrite <c>layout.json</c> every couple of seconds while the user browses:
/// <list type="bullet">
/// <item>a change to the pool is written at the next check (the app checks every 2 s);</item>
/// <item>a change only to the windows' identity (titles, placements) is written at most once per <see cref="IdentityInterval"/>;</item>
/// <item>exit and session end write whatever changed, at once (the caller skips this check).</item>
/// </list>
/// A crash therefore loses at most a minute of titles, and never a desktop assignment. Not thread-safe.
/// </summary>
public sealed class LayoutSaveCadence
{
    private PoolSnapshot? _saved;
    private DateTime _savedAt;

    /// <summary>Gets the shortest time between two writes for identity changes alone.</summary>
    public static TimeSpan IdentityInterval { get; } = TimeSpan.FromMinutes(1);

    /// <summary>Compares two snapshots.</summary>
    /// <param name="before">The earlier snapshot.</param>
    /// <param name="after">The later snapshot.</param>
    /// <returns>What changed. The session stamps aren't compared: they don't change within a run.</returns>
    public static LayoutChange Compare(PoolSnapshot before, PoolSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var pinnedBefore = before.Pinned ?? [];
        var pinnedAfter = after.Pinned ?? [];
        if (!before.Desktops.SequenceEqual(after.Desktops)
            || !before.Monitors.SequenceEqual(after.Monitors)
            || !before.Windows.Select(w => (w.Window, w.Desktop)).ToHashSet().SetEquals(after.Windows.Select(w => (w.Window, w.Desktop)))
            || before.Windows.Count != after.Windows.Count
            || !pinnedBefore.Select(p => p.Window).ToHashSet().SetEquals(pinnedAfter.Select(p => p.Window))
            || pinnedBefore.Count != pinnedAfter.Count)
        {
            return LayoutChange.Pool;
        }

        var fingerprints = before.Windows.Select(w => (w.Window, w.Fingerprint)).Concat(pinnedBefore.Select(p => (p.Window, p.Fingerprint)))
            .ToDictionary(x => x.Window, x => x.Fingerprint);
        bool same = after.Windows.Select(w => (w.Window, w.Fingerprint)).Concat(pinnedAfter.Select(p => (p.Window, p.Fingerprint)))
            .All(x => fingerprints.TryGetValue(x.Window, out var earlier) && Equals(earlier, x.Fingerprint));
        return same ? LayoutChange.None : LayoutChange.IdentityOnly;
    }

    /// <summary>Decides whether a snapshot is due to be written now, at a periodic check.</summary>
    /// <param name="current">The layout now.</param>
    /// <param name="now">The current time (UTC).</param>
    /// <returns><see langword="true"/> to write it; then call <see cref="Saved"/>.</returns>
    public bool IsDue(PoolSnapshot current, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(current);
        return _saved is null || Compare(_saved, current) switch
        {
            LayoutChange.Pool => true,
            LayoutChange.IdentityOnly => now - _savedAt >= IdentityInterval,
            _ => false,
        };
    }

    /// <summary>Notes that a snapshot was handed to the writer.</summary>
    /// <param name="snapshot">The snapshot written.</param>
    /// <param name="now">The current time (UTC).</param>
    public void Saved(PoolSnapshot snapshot, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _saved = snapshot;
        _savedAt = now;
    }

    /// <summary>Forgets the last write (it failed), so the next check writes again.</summary>
    public void Forget() => _saved = null;
}

namespace Deskswap.Core;

/// <summary>
/// Decides when to ask for each show of a switch so the windows' taskbar buttons come back in order (design §9):
/// Windows adds a button when a window is shown, so the windows must become visible one after the other, in
/// <see cref="TaskbarOrder"/>. Each app shows its window asynchronously, so the next window is asked for once the
/// previous one has landed, or once it took longer than a limit (an app that is slow or not responding then gets its
/// button late, at the end, rather than holding up the rest). The time is passed in. Not thread-safe.
/// </summary>
public sealed class ShowSequence
{
    private readonly List<WindowId> _waiting;
    private readonly TimeSpan _limit;
    private WindowId? _awaited;
    private TimeSpan _askedAt;

    /// <summary>Initializes a new instance of the <see cref="ShowSequence"/> class.</summary>
    /// <param name="inTaskbarOrder">The windows to show, first button first.</param>
    /// <param name="limit">The longest wait for one window before the next is asked for.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is negative.</exception>
    public ShowSequence(IEnumerable<WindowId> inTaskbarOrder, TimeSpan limit)
    {
        ArgumentNullException.ThrowIfNull(inTaskbarOrder);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, TimeSpan.Zero);
        _waiting = [.. inTaskbarOrder.Distinct()];
        _limit = limit;
    }

    /// <summary>Gets a value indicating whether every window has been asked for.</summary>
    public bool IsDone => _waiting.Count == 0;

    /// <summary>Gets how many windows were asked for before the one before them landed.</summary>
    public int WaitedOut { get; private set; }

    /// <summary>
    /// Gets the next window to ask for, if it is time: the first one at once; each other once the one asked for before
    /// has landed, or after the limit. Call again after asking for it (it returns the next one at once when the window
    /// asked for has already landed, e.g. it no longer exists).
    /// </summary>
    /// <param name="hasLanded">Whether a window asked for is now shown, or will never be (it is gone).</param>
    /// <param name="now">The time now, on any clock that only goes forward.</param>
    /// <returns>The window to ask for now; <see langword="null"/> if none yet, or none left.</returns>
    public WindowId? Next(Func<WindowId, bool> hasLanded, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(hasLanded);
        if (_waiting.Count == 0)
        {
            return null;
        }

        if (_awaited is { } awaited && !hasLanded(awaited))
        {
            if (now - _askedAt < _limit)
            {
                return null;
            }

            WaitedOut++;
        }

        var next = _waiting[0];
        _waiting.RemoveAt(0);
        _awaited = next;
        _askedAt = now;
        return next;
    }

    /// <summary>
    /// Takes windows out of the sequence without asking for them (a later switch hides them again).
    /// </summary>
    /// <param name="windows">The windows.</param>
    public void Remove(IEnumerable<WindowId> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var removed = windows.ToHashSet();
        _waiting.RemoveAll(removed.Contains);
    }

    /// <summary>Takes every window not asked for yet, in order, to ask for them all at once (the sequence is cut short).</summary>
    /// <returns>The windows, first button first.</returns>
    public IReadOnlyList<WindowId> TakeRest()
    {
        var rest = _waiting.ToList();
        _waiting.Clear();
        return rest;
    }
}

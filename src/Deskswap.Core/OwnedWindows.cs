namespace Deskswap.Core;

/// <summary>
/// A window owned by another (a dialog, a tool palette, a browser's bubble or toast), as seen on screen (design §7).
/// </summary>
/// <param name="Window">The owned window.</param>
/// <param name="Owner">The window at the top of its owner chain: the one Deskswap manages.</param>
/// <param name="IsVisible">Whether it is on screen (Deskswap's own hides and shows still in flight applied).</param>
public readonly record struct OwnedWindow(WindowId Window, WindowId Owner, bool IsVisible);

/// <summary>What to do with owned windows after looking at them (<see cref="OwnedWindows.Reconcile"/>).</summary>
/// <param name="Hide">Owned windows to hide: they are on screen while their owner is hidden.</param>
/// <param name="Show">Owned windows Deskswap hid whose owner is back on screen without them: show them again.</param>
/// <param name="Forget">Owned windows Deskswap hid that closed, or that their app showed with their owner: nothing to do.</param>
/// <param name="LeftAlone">Owned windows whose app keeps showing them while their owner is hidden: left on screen.</param>
public sealed record OwnedWindowChanges(
    IReadOnlyList<WindowId> Hide,
    IReadOnlyList<WindowId> Show,
    IReadOnlyList<WindowId> Forget,
    IReadOnlyList<WindowId> LeftAlone)
{
    /// <summary>Gets a value indicating whether there is nothing to do.</summary>
    public bool IsEmpty => Hide.Count == 0 && Show.Count == 0 && Forget.Count == 0 && LeftAlone.Count == 0;
}

/// <summary>
/// Makes owned windows leave and come back with their owner (design §7). Windows doesn't do it: hiding a window leaves
/// the windows it owns on screen (only minimizing takes them along), so Deskswap hides them itself, journals them like
/// any window it hides (design §8), and shows them again, above their owner, when the owner comes back.
/// </summary>
/// <remarks>
/// Owned windows aren't managed by the pool (design §7): they belong to whatever desktop their owner is on. Use on one
/// thread.
/// </remarks>
public sealed class OwnedWindows
{
    /// <summary>
    /// How many times an owned window is hidden again after its app showed it while its owner was hidden. After that it
    /// is left on screen, so an app that keeps showing it can't make Deskswap hide it over and over.
    /// </summary>
    public const int RehideLimit = 3;

    /// <summary>The owned windows Deskswap hid, with their owner.</summary>
    private readonly Dictionary<WindowId, WindowId> _hidden = [];

    /// <summary>How many times each owned window was hidden again while its owner stayed hidden.</summary>
    private readonly Dictionary<WindowId, int> _rehidden = [];

    /// <summary>Owned windows left on screen (<see cref="RehideLimit"/>) until their owner comes back or they close.</summary>
    private readonly Dictionary<WindowId, WindowId> _leftAlone = [];

    /// <summary>Gets the owned windows Deskswap hid, with their owner.</summary>
    public IReadOnlyDictionary<WindowId, WindowId> Hidden => _hidden;

    /// <summary>Gets a value indicating whether Deskswap hid this owned window.</summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> if it is one of <see cref="Hidden"/>.</returns>
    public bool Contains(WindowId window) => _hidden.ContainsKey(window);

    /// <summary>
    /// Chooses the owned windows that leave with their owners: those on screen. Call when the owners are hidden; the
    /// windows returned count as hidden from then on.
    /// </summary>
    /// <param name="owners">The windows being hidden.</param>
    /// <param name="owned">The owned windows on screen (at least those of <paramref name="owners"/>).</param>
    /// <returns>The owned windows to hide with them.</returns>
    public IReadOnlyList<WindowId> HideWith(IReadOnlySet<WindowId> owners, IEnumerable<OwnedWindow> owned)
    {
        ArgumentNullException.ThrowIfNull(owners);
        ArgumentNullException.ThrowIfNull(owned);
        var result = new List<WindowId>();
        foreach (var window in owned)
        {
            if (window.IsVisible && owners.Contains(window.Owner) && !_hidden.ContainsKey(window.Window))
            {
                _hidden[window.Window] = window.Owner;
                _leftAlone.Remove(window.Window);
                result.Add(window.Window);
            }
        }

        return result;
    }

    /// <summary>
    /// Takes the owned windows that come back with their owners. Call when the owners are shown; the windows returned
    /// no longer count as hidden, and the owners' windows left on screen are forgotten.
    /// </summary>
    /// <param name="owners">The windows being shown.</param>
    /// <returns>Each owned window to show, with its owner.</returns>
    public IReadOnlyList<OwnedWindow> TakeForShow(IEnumerable<WindowId> owners)
    {
        ArgumentNullException.ThrowIfNull(owners);
        var set = owners.ToHashSet();
        if (set.Count == 0 || (_hidden.Count == 0 && _leftAlone.Count == 0))
        {
            return [];
        }

        var result = new List<OwnedWindow>();
        foreach (var (window, owner) in _hidden.Where(pair => set.Contains(pair.Value)).ToList())
        {
            _hidden.Remove(window);
            _rehidden.Remove(window);
            result.Add(new OwnedWindow(window, owner, IsVisible: false));
        }

        foreach (var window in _leftAlone.Where(pair => set.Contains(pair.Value)).Select(pair => pair.Key).ToList())
        {
            _leftAlone.Remove(window);
            _rehidden.Remove(window);
        }

        return result;
    }

    /// <summary>
    /// Takes back owned windows <see cref="TakeForShow"/> gave out that were never shown: their owner was hidden again
    /// first.
    /// </summary>
    /// <param name="windows">The owned windows, with their owner.</param>
    public void Return(IEnumerable<OwnedWindow> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        foreach (var window in windows)
        {
            _hidden[window.Window] = window.Owner;
        }
    }

    /// <summary>
    /// Keeps owned windows with their owner between switches: an owned window that appeared while its owner is hidden
    /// (a dialog or a toast opened late) is hidden too; one whose owner came back without it is shown; one that closed
    /// is forgotten. The windows to hide count as hidden from then on; those to show, forget or leave alone no longer do.
    /// </summary>
    /// <param name="owned">
    /// The owned windows on screen, and those Deskswap hid that still exist, with Deskswap's own hides and shows still
    /// in flight applied.
    /// </param>
    /// <param name="hiddenOwners">The windows Deskswap hid (and isn't showing yet).</param>
    /// <returns>What to do.</returns>
    public OwnedWindowChanges Reconcile(IEnumerable<OwnedWindow> owned, IReadOnlySet<WindowId> hiddenOwners)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(hiddenOwners);
        List<WindowId> hide = [], show = [], forget = [], leftAlone = [];
        var seen = new HashSet<WindowId>();
        foreach (var window in owned)
        {
            if (!seen.Add(window.Window))
            {
                continue;
            }

            bool ownerHidden = hiddenOwners.Contains(window.Owner);
            if (_hidden.TryGetValue(window.Window, out var owner))
            {
                ownerHidden = hiddenOwners.Contains(owner);
                if (!ownerHidden)
                {
                    // Its owner is back (its app showed it, or the user went to it): it comes back too, unless it did.
                    _hidden.Remove(window.Window);
                    _rehidden.Remove(window.Window);
                    (window.IsVisible ? forget : show).Add(window.Window);
                }
                else if (window.IsVisible)
                {
                    // Its app showed it again while its owner is hidden.
                    int times = _rehidden.GetValueOrDefault(window.Window) + 1;
                    if (times > RehideLimit)
                    {
                        _hidden.Remove(window.Window);
                        _rehidden.Remove(window.Window);
                        _leftAlone[window.Window] = owner;
                        leftAlone.Add(window.Window);
                    }
                    else
                    {
                        _rehidden[window.Window] = times;
                        hide.Add(window.Window);
                    }
                }
            }
            else if (window.IsVisible && ownerHidden && !_leftAlone.ContainsKey(window.Window))
            {
                _hidden[window.Window] = window.Owner;
                hide.Add(window.Window);
            }
        }

        // Owned windows that closed: Windows destroys them with their owner, or their app closed them.
        foreach (var gone in _hidden.Keys.Where(w => !seen.Contains(w)).ToList())
        {
            _hidden.Remove(gone);
            _rehidden.Remove(gone);
            forget.Add(gone);
        }

        foreach (var gone in _leftAlone.Keys.Where(w => !seen.Contains(w)).ToList())
        {
            _leftAlone.Remove(gone);
            _rehidden.Remove(gone);
        }

        return new OwnedWindowChanges(hide, show, forget, leftAlone);
    }

    /// <summary>Forgets every owned window (all hidden windows were shown: "Show all windows", pause, exit).</summary>
    public void Clear()
    {
        _hidden.Clear();
        _rehidden.Clear();
        _leftAlone.Clear();
    }

    /// <summary>
    /// Puts each owned window above its owner in a stacking order: Windows keeps an owned window above its owner only
    /// when the owner moves, not when the owned window is placed below it. An owned window already above its owner keeps
    /// its place; one below it goes right above it, with the others that do, in the order they had.
    /// </summary>
    /// <param name="bottomMostFirst">The windows, bottom-most first (the last one ends up in front).</param>
    /// <param name="ownerOf">The owner of each owned window among them.</param>
    /// <returns>The windows, bottom-most first, each owned window above its owner.</returns>
    public static IReadOnlyList<WindowId> StackAboveOwners(IReadOnlyList<WindowId> bottomMostFirst, IReadOnlyDictionary<WindowId, WindowId> ownerOf)
    {
        ArgumentNullException.ThrowIfNull(bottomMostFirst);
        ArgumentNullException.ThrowIfNull(ownerOf);
        if (ownerOf.Count == 0)
        {
            return bottomMostFirst;
        }

        var placed = new HashSet<WindowId>();
        var waiting = new Dictionary<WindowId, List<WindowId>>(); // Owner not placed yet → owned windows that wait for it.
        var present = bottomMostFirst.ToHashSet();
        var result = new List<WindowId>(bottomMostFirst.Count);
        foreach (var window in bottomMostFirst)
        {
            if (ownerOf.TryGetValue(window, out var owner) && owner != window && present.Contains(owner) && !placed.Contains(owner))
            {
                if (!waiting.TryGetValue(owner, out var list))
                {
                    waiting[owner] = list = [];
                }

                list.Add(window);
                continue;
            }

            Place(window);
        }

        return result;

        void Place(WindowId window)
        {
            result.Add(window);
            placed.Add(window);
            if (waiting.Remove(window, out var owned))
            {
                foreach (var next in owned)
                {
                    Place(next);
                }
            }
        }
    }
}

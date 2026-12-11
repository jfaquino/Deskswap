namespace Deskswap.Core;

/// <summary>
/// The windows a change moves to another monitor while they stay on screen: a swap's, or a window moved to the desktop
/// shown on another monitor (design §3.5). Moving a window on screen waits for its app (each move is a synchronous
/// call into it, about 6–14 ms each for a browser), so these are moved after the switch, one after another in
/// taskbar order, on a thread of their own (design §12); every other move happens during the switch, as before.
/// </summary>
public static class TravellingWindows
{
    /// <summary>
    /// Splits a change's moves into those made during the switch and those that can be made after it: a window the
    /// change neither hides nor shows, whose monitor is known. A window it shows must be in place before it appears,
    /// one it hides is moved while it goes, and one coming back from an unknown place (its monitor came back, design
    /// §4) is put back where it was.
    /// </summary>
    /// <param name="changes">The changes.</param>
    /// <returns>Both lists, each in the order of <see cref="PoolChanges.Relocations"/>.</returns>
    public static (IReadOnlyList<WindowRelocation> DuringSwitch, IReadOnlyList<WindowRelocation> AfterSwitch) Split(PoolChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Relocations.Count == 0)
        {
            return ([], []);
        }

        var appearingOrGoing = changes.Hide.Concat(changes.Show).ToHashSet();
        var during = new List<WindowRelocation>();
        var after = new List<WindowRelocation>();
        foreach (var relocation in changes.Relocations)
        {
            (relocation.From is not null && !appearingOrGoing.Contains(relocation.Window) ? after : during).Add(relocation);
        }

        return (during, after);
    }

    /// <summary>
    /// Gets the windows as they will be once the moves still in flight have landed: each such window on the monitor it
    /// is going to. Until its move lands, a travelling window still sits on the monitor it left, and the pool would take
    /// that for the user moving it there (design §3.4).
    /// </summary>
    /// <param name="observed">The windows as observed.</param>
    /// <param name="inFlight">The monitor each window still being moved is going to.</param>
    /// <returns>The windows, in the same order; the same list when no observed window is in flight.</returns>
    public static IReadOnlyList<ObservedWindow> AsLanded(IReadOnlyList<ObservedWindow> observed, IReadOnlyDictionary<WindowId, MonitorId> inFlight)
    {
        ArgumentNullException.ThrowIfNull(observed);
        ArgumentNullException.ThrowIfNull(inFlight);
        if (inFlight.Count == 0 || !observed.Any(w => inFlight.ContainsKey(w.Id)))
        {
            return observed;
        }

        return [.. observed.Select(w => inFlight.TryGetValue(w.Id, out var to) ? w with { Monitor = to } : w)];
    }
}

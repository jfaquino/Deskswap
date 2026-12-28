using System.Text.Json.Serialization;

namespace Deskswap.Core;

/// <summary>Whether a window is shown normally, minimized or maximized.</summary>
public enum WindowShowState
{
    /// <summary>Neither minimized nor maximized (snapped windows included).</summary>
    Normal,

    /// <summary>Minimized.</summary>
    Minimized,

    /// <summary>Maximized.</summary>
    Maximized,
}

/// <summary>Where a window is and how it is shown.</summary>
/// <param name="Bounds">
/// For a normal window, where it is on screen; for a minimized or maximized one, where it goes when restored. Screen
/// coordinates.
/// </param>
/// <param name="State">How it is shown.</param>
/// <param name="RestoresToMaximized">Whether a minimized window comes back maximized.</param>
public readonly record struct WindowPlacement(ScreenRect Bounds, WindowShowState State, bool RestoresToMaximized = false)
{
    /// <summary>Gets whether the window was maximized, or minimized from maximized.</summary>
    [JsonIgnore]
    public bool IsMaximized => State == WindowShowState.Maximized || (State == WindowShowState.Minimized && RestoresToMaximized);
}

/// <summary>What to do to a window to put it back as it was before its monitor was disconnected.</summary>
/// <param name="Unminimize">Restore it without activating it: Windows minimized it when its monitor went away.</param>
/// <param name="MoveMaximized">Move it, still maximized, to its monitor: Windows moved it while maximized.</param>
public readonly record struct PlacementRepair(bool Unminimize, bool MoveMaximized);

/// <summary>
/// Remembers where each window on screen is, so that a monitor that is disconnected and reconnected gets its windows
/// back where they were (design §4). When a monitor goes away, Windows either moves its windows to another monitor or
/// minimizes them ("Minimize windows when a monitor is disconnected"), and moves their restore position to another
/// monitor too. Deskswap hides them with their desktop, so Windows never puts them back: Deskswap does, from what it saw
/// while the monitor was still there.
/// </summary>
public sealed class WindowPlacements
{
    private readonly Dictionary<WindowId, (MonitorId Monitor, WindowPlacement Placement)> _seen = [];
    private readonly Dictionary<WindowId, (MonitorId Monitor, WindowPlacement Placement)> _parked = [];

    /// <summary>Gets the number of windows remembered for a monitor that is gone.</summary>
    public int ParkedCount => _parked.Count;

    /// <summary>
    /// Notes where windows on screen are. Call it only while the displays are settled: once Windows starts rearranging
    /// them, what it does isn't where the user left them. Windows whose monitor is gone are left as they were noted.
    /// </summary>
    /// <param name="onScreen">The windows on screen, with the monitor they are on and their placement.</param>
    public void Observe(IEnumerable<(WindowId Window, MonitorId Monitor, WindowPlacement Placement)> onScreen)
    {
        ArgumentNullException.ThrowIfNull(onScreen);
        foreach (var (window, monitor, placement) in onScreen)
        {
            if (!_parked.ContainsKey(window))
            {
                _seen[window] = (monitor, placement);
            }
        }
    }

    /// <summary>Forgets windows that are gone.</summary>
    /// <param name="alive">Every window that still exists (on screen or hidden).</param>
    public void KeepOnly(IReadOnlySet<WindowId> alive)
    {
        ArgumentNullException.ThrowIfNull(alive);
        foreach (var window in _seen.Keys.Where(w => !alive.Contains(w)).ToList())
        {
            _seen.Remove(window);
        }

        foreach (var window in _parked.Keys.Where(w => !alive.Contains(w)).ToList())
        {
            _parked.Remove(window);
        }
    }

    /// <summary>
    /// Keeps, for each window last seen on a monitor that is now gone, where it was: what Windows does to it from now
    /// on isn't noted over it.
    /// </summary>
    /// <param name="connected">The monitors now connected.</param>
    public void MonitorsChanged(IEnumerable<MonitorId> connected)
    {
        ArgumentNullException.ThrowIfNull(connected);
        var now = connected.ToHashSet();
        foreach (var (window, seen) in _seen.Where(s => !now.Contains(s.Value.Monitor)).ToList())
        {
            _parked[window] = seen;
            _seen.Remove(window);
        }
    }

    /// <summary>
    /// Takes where a window was before its monitor went away, if it is coming back to that same monitor. A window whose
    /// desktop comes back on another monitor is moved there as any window that travels is (design §3.5).
    /// </summary>
    /// <param name="window">The window coming back.</param>
    /// <param name="monitor">The monitor it is coming back to.</param>
    /// <returns>Its placement then, or <see langword="null"/>.</returns>
    public WindowPlacement? TakeParked(WindowId window, MonitorId monitor)
    {
        if (!_parked.TryGetValue(window, out var parked))
        {
            return null;
        }

        _parked.Remove(window);
        return parked.Monitor == monitor ? parked.Placement : null;
    }

    /// <summary>
    /// Gets where a window was last seen on screen: on a connected monitor, or on one that is gone (where it goes back
    /// when that monitor returns). A hidden window was last seen before it was hidden.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>Its monitor and placement, or <see langword="null"/> if it hasn't been seen on screen.</returns>
    public (MonitorId Monitor, WindowPlacement Placement)? LastSeen(WindowId window) =>
        _parked.TryGetValue(window, out var parked) ? parked
        : _seen.TryGetValue(window, out var seen) ? seen
        : null;

    /// <summary>Forgets everything.</summary>
    public void Clear()
    {
        _seen.Clear();
        _parked.Clear();
    }

    /// <summary>Decides what to do to a window to put it back as it was, beyond setting its position.</summary>
    /// <param name="before">Where it was before its monitor went away.</param>
    /// <param name="now">How it is shown now.</param>
    /// <returns>What to do.</returns>
    public static PlacementRepair Repair(WindowPlacement before, WindowShowState now) =>
        new(
            Unminimize: now == WindowShowState.Minimized && before.State != WindowShowState.Minimized,
            MoveMaximized: now == WindowShowState.Maximized && before.State == WindowShowState.Maximized);
}

namespace Deskswap.Core;

/// <summary>A serializable copy of the pool, used to restore it after Deskswap restarts or the computer reboots (design §5.3).</summary>
/// <param name="Desktops">The desktops, in order (index 0 is desktop 1).</param>
/// <param name="Monitors">
/// Which desktop each monitor showed: connected monitors first, then disconnected monitors Deskswap remembers so
/// they get their desktop back when reconnected (design §4).
/// </param>
/// <param name="Windows">Which desktop each window belonged to.</param>
/// <param name="Pinned">Windows pinned to every desktop of their monitor; <see langword="null"/> in older files.</param>
/// <param name="TakenIn">
/// The boot and sign-in the snapshot was taken in, to tell a Deskswap restart from a reboot (m4-plan §2.1.2);
/// <see langword="null"/> in schema 1 files and in a snapshot the pool made, before the app stamps it.
/// </param>
public sealed record PoolSnapshot(
    IReadOnlyList<DesktopSnapshot> Desktops,
    IReadOnlyList<MonitorAssignment> Monitors,
    IReadOnlyList<WindowAssignment> Windows,
    IReadOnlyList<PinnedWindow>? Pinned = null,
    SessionStamp? TakenIn = null)
{
    /// <summary>
    /// Returns this snapshot with each window's fingerprint and the session it is taken in. A window
    /// <paramref name="fingerprintOf"/> returns <see langword="null"/> for keeps the fingerprint it has, if any.
    /// </summary>
    /// <param name="fingerprintOf">Gives a window's fingerprint, or <see langword="null"/> if it isn't known.</param>
    /// <param name="takenIn">The boot and sign-in it is taken in.</param>
    /// <returns>The stamped snapshot.</returns>
    public PoolSnapshot WithIdentity(Func<WindowId, WindowFingerprint?> fingerprintOf, SessionStamp? takenIn)
    {
        ArgumentNullException.ThrowIfNull(fingerprintOf);
        return this with
        {
            Windows = [.. Windows.Select(w => w with { Fingerprint = fingerprintOf(w.Window) ?? w.Fingerprint })],
            Pinned = Pinned is null ? null : [.. Pinned.Select(p => p with { Fingerprint = fingerprintOf(p.Window) ?? p.Fingerprint })],
            TakenIn = takenIn,
        };
    }
}

/// <summary>A desktop in a <see cref="PoolSnapshot"/>.</summary>
/// <param name="Id">The desktop's id.</param>
/// <param name="Name">The desktop's name, if any.</param>
/// <param name="LastMonitor">The monitor that showed the desktop most recently, if any.</param>
public sealed record DesktopSnapshot(DesktopId Id, string? Name, MonitorId? LastMonitor);

/// <summary>A monitor and the desktop it showed.</summary>
/// <param name="Monitor">The monitor.</param>
/// <param name="Desktop">The desktop it showed.</param>
public sealed record MonitorAssignment(MonitorId Monitor, DesktopId Desktop);

/// <summary>A window and the desktop it belonged to.</summary>
/// <param name="Window">The window. Exact while the window lives; after a reboot, nothing in it matches.</param>
/// <param name="Desktop">The desktop it belonged to.</param>
/// <param name="Fingerprint">
/// What the window can be recognized by after a reboot (design §5.3); <see langword="null"/> in schema 1 files and
/// for a window not read yet.
/// </param>
public sealed record WindowAssignment(WindowId Window, DesktopId Desktop, WindowFingerprint? Fingerprint = null);

/// <summary>A window pinned to every desktop of its monitor (design §3.6).</summary>
/// <param name="Window">The window.</param>
/// <param name="Fingerprint">
/// What the window can be recognized by after a reboot, with the monitor it is pinned on; <see langword="null"/> in
/// schema 1 files and for a window not read yet.
/// </param>
public sealed record PinnedWindow(WindowId Window, WindowFingerprint? Fingerprint = null);

/// <summary>A read-only view of one desktop in the pool.</summary>
/// <param name="Id">The desktop's id.</param>
/// <param name="Number">The desktop's 1-based number (its position in the pool).</param>
/// <param name="Name">The desktop's name, if any.</param>
/// <param name="ShownOn">The monitor showing the desktop, or <see langword="null"/> if it is hidden.</param>
/// <param name="Windows">The windows on the desktop.</param>
/// <param name="LastMonitor">The monitor that showed it most recently, if any (its windows are there).</param>
public sealed record DesktopInfo(DesktopId Id, int Number, string? Name, MonitorId? ShownOn, IReadOnlyCollection<WindowId> Windows, MonitorId? LastMonitor = null);

/// <summary>A window as the platform currently sees it, used by <see cref="DesktopPool.Reconcile"/>.</summary>
/// <param name="Id">The window.</param>
/// <param name="Monitor">The monitor the window is physically on.</param>
/// <param name="IsVisible">Whether the window is currently visible (shown, possibly minimized).</param>
public sealed record ObservedWindow(WindowId Id, MonitorId Monitor, bool IsVisible);

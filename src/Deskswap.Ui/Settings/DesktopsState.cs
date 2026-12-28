using Deskswap.Core;
using Deskswap.Ui.Overview;

namespace Deskswap.Ui.Settings;

/// <summary>The monitors and desktops as they are now, for the settings window.</summary>
/// <param name="Monitors">The monitors and the desktop each shows.</param>
/// <param name="Desktops">Every desktop, in order.</param>
/// <param name="CanAdd">Whether there is room for another desktop.</param>
/// <param name="CanRemove">Whether a desktop can be removed (one per monitor must remain).</param>
/// <param name="IsPaused">Whether Deskswap is paused, so desktops can't be changed.</param>
public sealed record DesktopsState(
    IReadOnlyList<OverviewMonitor> Monitors,
    IReadOnlyList<OverviewDesktop> Desktops,
    bool CanAdd,
    bool CanRemove,
    bool IsPaused)
{
    /// <summary>Gets the desktop a monitor shows.</summary>
    /// <param name="monitor">The monitor.</param>
    /// <returns>The desktop.</returns>
    internal OverviewDesktop ShownOn(OverviewMonitor monitor) => Desktops.First(d => d.Id == monitor.Shown);

    /// <summary>Tells whether another state would be drawn the same.</summary>
    /// <param name="other">The other state.</param>
    /// <returns><see langword="true"/> if it would.</returns>
    internal bool LooksLike(DesktopsState? other) =>
        other is not null && CanAdd == other.CanAdd && CanRemove == other.CanRemove && IsPaused == other.IsPaused
        && Monitors.SequenceEqual(other.Monitors)
        && Desktops.Count == other.Desktops.Count && Desktops.Zip(other.Desktops).All(pair => LooksLike(pair.First, pair.Second));

    /// <summary>Tells whether two desktops' cards would be drawn the same.</summary>
    /// <param name="one">One desktop.</param>
    /// <param name="other">The other.</param>
    /// <returns><see langword="true"/> if they would.</returns>
    internal static bool LooksLike(OverviewDesktop one, OverviewDesktop other) =>
        one with { Windows = other.Windows } == other && one.Windows.SequenceEqual(other.Windows);
}

/// <summary>What the settings window asks the app to do with desktops. The app then calls <see cref="SettingsHost.RefreshDesktops"/>.</summary>
public interface IDesktopActions
{
    /// <summary>Reads the monitors and desktops as they are now.</summary>
    /// <returns>The state.</returns>
    DesktopsState Read();

    /// <summary>Shows a desktop on a monitor; if another monitor shows it, the two trade desktops. Focus stays where it is.</summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="desktop">The desktop.</param>
    void Show(MonitorId monitor, DesktopId desktop);

    /// <summary>Renames a desktop.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="name">The new name, or <see langword="null"/> for none.</param>
    void Rename(DesktopId desktop, string? name);

    /// <summary>Adds a desktop at the end.</summary>
    void Add();

    /// <summary>Removes a desktop; its windows go to a neighbor.</summary>
    /// <param name="desktop">The desktop.</param>
    void Remove(DesktopId desktop);

    /// <summary>Moves a desktop to another place in the order.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="number">Its new 1-based number.</param>
    void Move(DesktopId desktop, int number);
}

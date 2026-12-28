namespace Deskswap.Core;

/// <summary>What a click on the overview button does (<see cref="OverviewButton.OnClick"/>).</summary>
public enum OverviewButtonAction
{
    /// <summary>Opens the overview, or closes it, as its shortcut does.</summary>
    Toggle,

    /// <summary>Says on screen that Deskswap is paused, and how to resume.</summary>
    SayPaused,

    /// <summary>Nothing: the click is dropped.</summary>
    Nothing,
}

/// <summary>The rules of the taskbar button that opens the overview (design §6.5).</summary>
public static class OverviewButton
{
    /// <summary>
    /// The AppUserModelID of the button. It keeps the button apart from the settings window's and ties it to its pin, so
    /// it must never change: pins made before would stop belonging to it.
    /// </summary>
    public const string AppId = "Deskswap.Overview";

    /// <summary>The AppUserModelID of the settings window, which would otherwise join the pin that started Deskswap.</summary>
    public const string SettingsAppId = "Deskswap.Settings";

    /// <summary>Gets the IDs of Deskswap's own taskbar buttons, which stand for no window on a desktop.</summary>
    public static IReadOnlyList<string> OwnAppIds { get; } = [AppId, SettingsAppId];

    /// <summary>
    /// Decides what a click does. While Deskswap is paused there is no overview, but a button that does nothing looks
    /// broken, so it says why.
    /// </summary>
    /// <param name="isPaused">The user paused Deskswap, or an error did.</param>
    /// <param name="isSessionEnding">Windows is signing out or shutting down.</param>
    /// <param name="isDisplayChanging">Monitors are changing: Deskswap waits until they settle.</param>
    /// <returns>What to do.</returns>
    public static OverviewButtonAction OnClick(bool isPaused, bool isSessionEnding, bool isDisplayChanging) =>
        isSessionEnding ? OverviewButtonAction.Nothing
        : isPaused ? OverviewButtonAction.SayPaused
        : isDisplayChanging ? OverviewButtonAction.Nothing
        : OverviewButtonAction.Toggle;

    /// <summary>
    /// Chooses the monitors to put a button window on. Two of them on one taskbar would share a button, and a click would
    /// open Windows' list of windows instead of the overview, so there is one per taskbar only when each taskbar shows
    /// just its own monitor's windows.
    /// </summary>
    /// <param name="showsOwnWindowsOnly">Whether Windows shows each window's button only on the taskbar where it is open.</param>
    /// <param name="withTaskbar">The monitors that have a taskbar.</param>
    /// <param name="main">The main monitor.</param>
    /// <returns>The monitors.</returns>
    public static IReadOnlyList<MonitorId> MonitorsFor(bool showsOwnWindowsOnly, IEnumerable<MonitorId> withTaskbar, MonitorId main)
    {
        ArgumentNullException.ThrowIfNull(withTaskbar);
        return showsOwnWindowsOnly && withTaskbar.Distinct().ToList() is { Count: > 0 } all ? all : [main];
    }
}

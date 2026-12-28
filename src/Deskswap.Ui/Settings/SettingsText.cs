namespace Deskswap.Ui.Settings;

/// <summary>Localized text of the settings window; the app fills it in (design §11).</summary>
public sealed record SettingsText
{
    /// <summary>Gets the window's title.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the name of the list of pages, for screen readers.</summary>
    public required string Pages { get; init; }

    /// <summary>Gets the General page's name.</summary>
    public required string General { get; init; }

    /// <summary>Gets the Shortcuts page's name.</summary>
    public required string Shortcuts { get; init; }

    /// <summary>Gets the text of the Shortcuts page itself.</summary>
    public required ShortcutsText ShortcutsPage { get; init; }

    /// <summary>Gets the About page's name.</summary>
    public required string About { get; init; }

    /// <summary>Gets the product's version line.</summary>
    public required string Version { get; init; }

    /// <summary>Gets what Deskswap is, in a line.</summary>
    public required string Tagline { get; init; }

    /// <summary>Gets the word next to a switch that is on.</summary>
    public required string On { get; init; }

    /// <summary>Gets the word next to a switch that is off.</summary>
    public required string Off { get; init; }

    /// <summary>Gets what screen readers call a toggle switch.</summary>
    public required string ToggleSwitch { get; init; }

    /// <summary>Gets the Desktops page's name.</summary>
    public required string Desktops { get; init; }

    /// <summary>Gets the heading over every desktop.</summary>
    public required string AllDesktops { get; init; }

    /// <summary>Gets what to do on the Desktops page.</summary>
    public required string MonitorsHint { get; init; }

    /// <summary>Gets what to do there with one monitor.</summary>
    public required string OneMonitorHint { get; init; }

    /// <summary>Gets why desktops can't be changed while paused.</summary>
    public required string PausedHint { get; init; }

    /// <summary>Gets the action that moves a desktop one place toward the first.</summary>
    public required string MoveEarlier { get; init; }

    /// <summary>Gets the action that moves a desktop one place toward the last.</summary>
    public required string MoveLater { get; init; }

    /// <summary>Gets the button on the General page that opens the Desktops page.</summary>
    public required string ManageDesktops { get; init; }

    /// <summary>Gets the title of the desktops at a glance, on the General page.</summary>
    public required string DesktopsNow { get; init; }

    /// <summary>Gets the function that names the button that shows a desktop.</summary>
    public required Func<string, string> ShowDesktop { get; init; }

    /// <summary>Gets the function that names the action that shows a desktop on a monitor.</summary>
    public required Func<string, string> ShowOn { get; init; }

    /// <summary>Gets the function that says a monitor was chosen.</summary>
    public required Func<string, string> ChooseFor { get; init; }

    /// <summary>Gets the function that names a desktop's name box, for screen readers.</summary>
    public required Func<int, string> NameOf { get; init; }

    /// <summary>Gets the function that names a desktop's menu button, for screen readers.</summary>
    public required Func<string, string> MoreFor { get; init; }

    /// <summary>Gets the function that says which desktop (second) a monitor (first) shows.</summary>
    public required Func<string, string, string> NowShowing { get; init; }

    /// <summary>Gets the function that says two desktops traded monitors.</summary>
    public required Func<string, string, string> TradedPlaces { get; init; }

    /// <summary>Gets the button that adds a desktop.</summary>
    public required string NewDesktop { get; init; }

    /// <summary>Gets the action that renames a desktop.</summary>
    public required string Rename { get; init; }

    /// <summary>Gets the action that removes a desktop.</summary>
    public required string Remove { get; init; }

    /// <summary>Gets the function that says which monitor shows a desktop.</summary>
    public required Func<string, string> ShownOn { get; init; }

    /// <summary>Gets the function that names a desktop without a name of its own.</summary>
    public required Func<int, string> DesktopNumber { get; init; }

    /// <summary>Gets the function that says how many windows a desktop has.</summary>
    public required Func<int, string> CountWindows { get; init; }

    /// <summary>Gets the heading of the switching and overview settings.</summary>
    public required string DesktopsSection { get; init; }

    /// <summary>Gets the slide setting's name.</summary>
    public required string Slide { get; init; }

    /// <summary>Gets the slide setting's description.</summary>
    public required string SlideDetail { get; init; }

    /// <summary>Gets the name of the setting for minimized windows in the overview.</summary>
    public required string Minimized { get; init; }

    /// <summary>Gets its description.</summary>
    public required string MinimizedDetail { get; init; }

    /// <summary>Gets the choice that shows a minimized window's last content.</summary>
    public required string MinimizedLastContent { get; init; }

    /// <summary>Gets the choice that shows a minimized window's app icon.</summary>
    public required string MinimizedAppIcon { get; init; }

    /// <summary>Gets the name of the setting that puts an overview button on the taskbar.</summary>
    public required string OverviewButton { get; init; }

    /// <summary>Gets its description, which says how to pin it.</summary>
    public required string OverviewButtonDetail { get; init; }

    /// <summary>Gets the name of the row about Windows' own Task View button.</summary>
    public required string TaskView { get; init; }

    /// <summary>Gets its description.</summary>
    public required string TaskViewDetail { get; init; }

    /// <summary>Gets the button that opens Windows' taskbar settings.</summary>
    public required string OpenTaskbarSettings { get; init; }

    /// <summary>Gets the heading of the settings for after a restart.</summary>
    public required string RestartSection { get; init; }

    /// <summary>Gets the name of the setting that starts Deskswap with Windows.</summary>
    public required string Startup { get; init; }

    /// <summary>Gets its description.</summary>
    public required string StartupDetail { get; init; }

    /// <summary>Gets its description while the user has it turned off in Windows' own page.</summary>
    public required string StartupOffInWindows { get; init; }

    /// <summary>Gets the function that describes it while Windows starts another copy, given that copy's path.</summary>
    public required Func<string, string> StartupOtherCopy { get; init; }

    /// <summary>Gets the name of the setting that starts Deskswap as administrator.</summary>
    public required string StartupAdmin { get; init; }

    /// <summary>Gets what that does and costs.</summary>
    public required string StartupAdminDetail { get; init; }

    /// <summary>Gets the warning when any program can change Deskswap's folder.</summary>
    public required string StartupAdminFolder { get; init; }

    /// <summary>Gets what is wrong when its task was turned off or changed in Task Scheduler.</summary>
    public required string StartupAdminChanged { get; init; }

    /// <summary>Gets the function that says the copy its task starts, at a path, is gone.</summary>
    public required Func<string, string> StartupAdminCopyGone { get; init; }

    /// <summary>Gets what to say when Windows didn't say whether it is on.</summary>
    public required string StartupAdminUnknown { get; init; }

    /// <summary>Gets what to say after the user said no to Windows' question.</summary>
    public required string StartupAdminDeclined { get; init; }

    /// <summary>Gets what to say after a change that didn't work.</summary>
    public required string StartupAdminFailed { get; init; }

    /// <summary>Gets the button that opens Windows' Startup apps page.</summary>
    public required string OpenStartupApps { get; init; }

    /// <summary>Gets the one-time question whether to start with Windows.</summary>
    public required string StartupOffer { get; init; }

    /// <summary>Gets what that would do.</summary>
    public required string StartupOfferDetail { get; init; }

    /// <summary>Gets the button that says yes to it.</summary>
    public required string TurnOn { get; init; }

    /// <summary>Gets the button that says no to it.</summary>
    public required string NotNow { get; init; }

    /// <summary>Gets the restore setting's name.</summary>
    public required string Restore { get; init; }

    /// <summary>Gets the restore setting's description.</summary>
    public required string RestoreDetail { get; init; }

    /// <summary>Gets the restore period's name.</summary>
    public required string RestorePeriod { get; init; }

    /// <summary>Gets the restore period's description.</summary>
    public required string RestorePeriodDetail { get; init; }

    /// <summary>Gets the function that writes a restore period ("2 minutes").</summary>
    public required Func<TimeSpan, string> FormatPeriod { get; init; }
}

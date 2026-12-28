using System.Globalization;
using System.Resources;

namespace Deskswap.App.Resources;

/// <summary>
/// Localized UI text (design §11). English is the neutral language; Spanish lives in <c>Strings.es.resx</c>.
/// The language follows the Windows display language.
/// </summary>
internal static class Strings
{
    private static readonly ResourceManager Manager = new("Deskswap.App.Resources.Strings", typeof(Strings).Assembly);

    public static string AppTooltip => Get(nameof(AppTooltip));

    public static string AppTooltipPaused => Get(nameof(AppTooltipPaused));

    public static string MenuShowAllAndPause => Get(nameof(MenuShowAllAndPause));

    public static string MenuResume => Get(nameof(MenuResume));

    public static string MenuExit => Get(nameof(MenuExit));

    public static string IndicatorAdded => Get(nameof(IndicatorAdded));

    public static string IndicatorRemoved => Get(nameof(IndicatorRemoved));

    public static string IndicatorEdge => Get(nameof(IndicatorEdge));

    public static string IndicatorMinimumReached => Get(nameof(IndicatorMinimumReached));

    public static string NotifyPaused => Get(nameof(NotifyPaused));

    public static string NotifyError => Get(nameof(NotifyError));

    public static string NotifyHookFailed => Get(nameof(NotifyHookFailed));

    public static string NotifyLayoutReset => Get(nameof(NotifyLayoutReset));

    public static string NotifySettingsFromBackup => Get(nameof(NotifySettingsFromBackup));

    public static string NotifySettingsReset => Get(nameof(NotifySettingsReset));

    public static string NotifySettingsUnreadable => Get(nameof(NotifySettingsUnreadable));

    public static string NotifyElevated => Get(nameof(NotifyElevated));

    public static string ElevatedInFrontDetail => Get(nameof(ElevatedInFrontDetail));

    public static string ElevatedAppFallback => Get(nameof(ElevatedAppFallback));

    public static string OverviewButtonName => Get(nameof(OverviewButtonName));

    public static string PausedTitle => Get(nameof(PausedTitle));

    public static string PausedDetail => Get(nameof(PausedDetail));

    public static string SettingsOverviewButton => Get(nameof(SettingsOverviewButton));

    public static string SettingsOverviewButtonDetail => Get(nameof(SettingsOverviewButtonDetail));

    public static string SettingsTaskView => Get(nameof(SettingsTaskView));

    public static string SettingsTaskViewDetail => Get(nameof(SettingsTaskViewDetail));

    public static string SettingsOpenTaskbarSettings => Get(nameof(SettingsOpenTaskbarSettings));

    public static string MenuRestartAsAdministrator => Get(nameof(MenuRestartAsAdministrator));

    public static string ElevatedInFrontTitle(string app) => Format(nameof(ElevatedInFrontTitle), app);

    public static string IndicatorPinned => Get(nameof(IndicatorPinned));

    public static string IndicatorUnpinned => Get(nameof(IndicatorUnpinned));

    public static string IndicatorWindowMoved => Get(nameof(IndicatorWindowMoved));

    public static string DesktopNumber(int number) => Format(nameof(DesktopNumber), number);

    public static string IndicatorNotAvailable(int number) => Format(nameof(IndicatorNotAvailable), number);

    public static string IndicatorMaximumReached(int maximum) => Format(nameof(IndicatorMaximumReached), maximum);

    public static string NotifyRecovered(int count) => Format(nameof(NotifyRecovered), count);

    public static string OverviewNoWindows => Get(nameof(OverviewNoWindows));

    public static string OverviewNewDesktop => Get(nameof(OverviewNewDesktop));

    public static string OverviewRename => Get(nameof(OverviewRename));

    public static string OverviewRemove => Get(nameof(OverviewRemove));

    public static string OverviewCannotRemove => Get(nameof(OverviewCannotRemove));

    public static string OverviewMoveTo => Get(nameof(OverviewMoveTo));

    public static string OverviewPin => Get(nameof(OverviewPin));

    public static string OverviewUnpin => Get(nameof(OverviewUnpin));

    public static string MonitorLeft => Get(nameof(MonitorLeft));

    public static string MonitorRight => Get(nameof(MonitorRight));

    public static string MonitorCenter => Get(nameof(MonitorCenter));

    /// <summary>Gets the format string "Shown on {0}" (the overview fills in the monitor).</summary>
    public static string OverviewShownOn => Get(nameof(OverviewShownOn));

    public static string OverviewScrollLeft => Get(nameof(OverviewScrollLeft));

    public static string OverviewScrollRight => Get(nameof(OverviewScrollRight));

    public static string AppWindowsThisMonitor => Get(nameof(AppWindowsThisMonitor));

    public static string ShownOnMonitor(string monitor) => Format(nameof(OverviewShownOn), monitor);

    public static string MonitorNumber(int number) => Format(nameof(MonitorNumber), number);

    public static string MenuSettings => Get(nameof(MenuSettings));

    public static string SettingsTitle => Get(nameof(SettingsTitle));

    public static string SettingsPages => Get(nameof(SettingsPages));

    public static string SettingsGeneral => Get(nameof(SettingsGeneral));

    public static string SettingsShortcuts => Get(nameof(SettingsShortcuts));

    public static string NotifyPauseShortcut(string chord) => Format(nameof(NotifyPauseShortcut), chord);

    /// <summary>Gets a text of the Shortcuts page.</summary>
    /// <param name="name">Its name, without the "Shortcuts" all of them start with.</param>
    /// <param name="arguments">What goes in its places.</param>
    public static string Shortcut(string name, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, FindShortcut(name) ?? name, arguments);

    /// <summary>Gets a text of the Shortcuts page, or <see langword="null"/> if there is none by that name.</summary>
    public static string? FindShortcut(string name) => Manager.GetString("Shortcuts" + name, CultureInfo.CurrentUICulture);

    public static string SettingsAbout => Get(nameof(SettingsAbout));

    public static string SettingsTagline => Get(nameof(SettingsTagline));

    public static string SettingsOn => Get(nameof(SettingsOn));

    public static string SettingsOff => Get(nameof(SettingsOff));

    public static string SettingsToggleSwitch => Get(nameof(SettingsToggleSwitch));

    public static string SettingsDesktopsSection => Get(nameof(SettingsDesktopsSection));

    public static string SettingsSlide => Get(nameof(SettingsSlide));

    public static string SettingsSlideDetail => Get(nameof(SettingsSlideDetail));

    public static string SettingsMinimized => Get(nameof(SettingsMinimized));

    public static string SettingsMinimizedDetail => Get(nameof(SettingsMinimizedDetail));

    public static string SettingsMinimizedLastContent => Get(nameof(SettingsMinimizedLastContent));

    public static string SettingsMinimizedAppIcon => Get(nameof(SettingsMinimizedAppIcon));

    public static string SettingsRestartSection => Get(nameof(SettingsRestartSection));

    public static string NotifyStartupOffer => Get(nameof(NotifyStartupOffer));

    public static string SettingsStartup => Get(nameof(SettingsStartup));

    public static string SettingsStartupDetail => Get(nameof(SettingsStartupDetail));

    public static string SettingsStartupOffInWindows => Get(nameof(SettingsStartupOffInWindows));

    public static string SettingsStartupOtherCopy(string path) => Format(nameof(SettingsStartupOtherCopy), path);

    public static string NotifyStartupCopyGone => Get(nameof(NotifyStartupCopyGone));

    public static string SettingsStartupAdmin => Get(nameof(SettingsStartupAdmin));

    public static string SettingsStartupAdminDetail => Get(nameof(SettingsStartupAdminDetail));

    public static string SettingsStartupAdminFolder => Get(nameof(SettingsStartupAdminFolder));

    public static string SettingsStartupAdminChanged => Get(nameof(SettingsStartupAdminChanged));

    public static string SettingsStartupAdminCopyGone(string path) => Format(nameof(SettingsStartupAdminCopyGone), path);

    public static string SettingsStartupAdminUnknown => Get(nameof(SettingsStartupAdminUnknown));

    public static string SettingsStartupAdminDeclined => Get(nameof(SettingsStartupAdminDeclined));

    public static string SettingsStartupAdminFailed => Get(nameof(SettingsStartupAdminFailed));

    public static string SettingsOpenStartupApps => Get(nameof(SettingsOpenStartupApps));

    public static string SettingsStartupOffer => Get(nameof(SettingsStartupOffer));

    public static string SettingsStartupOfferDetail => Get(nameof(SettingsStartupOfferDetail));

    public static string SettingsTurnOn => Get(nameof(SettingsTurnOn));

    public static string SettingsNotNow => Get(nameof(SettingsNotNow));

    public static string SettingsRestore => Get(nameof(SettingsRestore));

    public static string SettingsRestoreDetail => Get(nameof(SettingsRestoreDetail));

    public static string SettingsRestorePeriod => Get(nameof(SettingsRestorePeriod));

    public static string SettingsRestorePeriodDetail => Get(nameof(SettingsRestorePeriodDetail));

    public static string SettingsDesktops => Get(nameof(SettingsDesktops));

    public static string SettingsAllDesktops => Get(nameof(SettingsAllDesktops));

    public static string SettingsMonitorsHint => Get(nameof(SettingsMonitorsHint));

    public static string SettingsOneMonitorHint => Get(nameof(SettingsOneMonitorHint));

    public static string SettingsPausedHint => Get(nameof(SettingsPausedHint));

    public static string SettingsMoveEarlier => Get(nameof(SettingsMoveEarlier));

    public static string SettingsMoveLater => Get(nameof(SettingsMoveLater));

    public static string SettingsManageDesktops => Get(nameof(SettingsManageDesktops));

    public static string SettingsDesktopsNow => Get(nameof(SettingsDesktopsNow));

    public static string SettingsShowDesktop(string name) => Format(nameof(SettingsShowDesktop), name);

    public static string SettingsShowOn(string name) => Format(nameof(SettingsShowOn), name);

    public static string SettingsChooseFor(string name) => Format(nameof(SettingsChooseFor), name);

    public static string SettingsNameOf(int number) => Format(nameof(SettingsNameOf), number);

    public static string SettingsMoreFor(string name) => Format(nameof(SettingsMoreFor), name);

    public static string SettingsNowShowing(string first, string second) => string.Format(CultureInfo.CurrentCulture, Get(nameof(SettingsNowShowing)), first, second);

    public static string SettingsTradedPlaces(string first, string second) => string.Format(CultureInfo.CurrentCulture, Get(nameof(SettingsTradedPlaces)), first, second);

    public static string ShownOn(string monitor) => Format(nameof(OverviewShownOn), monitor);

    public static string WindowCount(int count) =>
        count == 0 ? Get("SettingsNoWindows") : count == 1 ? Get("SettingsOneWindow") : Format("SettingsWindows", count);

    /// <summary>Writes a period: whole minutes as minutes, anything else in seconds.</summary>
    public static string Period(TimeSpan period) =>
        period == TimeSpan.FromMinutes(1) ? Get("SettingsOneMinute")
        : period.TotalSeconds % 60 == 0 ? Format("SettingsMinutes", (int)period.TotalMinutes)
        : Format("SettingsSeconds", (int)period.TotalSeconds);

    private static string Get(string name) => Manager.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    private static string Format(string name, object argument) => string.Format(CultureInfo.CurrentCulture, Get(name), argument);
}

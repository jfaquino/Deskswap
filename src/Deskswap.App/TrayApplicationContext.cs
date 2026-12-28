using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Deskswap.App.Resources;
using Deskswap.Core;
using Deskswap.Core.Input;
using Deskswap.Platform;
using Deskswap.Ui.Settings;
using Microsoft.Win32;

namespace Deskswap.App;

/// <summary>
/// Runs Deskswap as a system-tray app: wires the keyboard hook, timers and system events to the
/// <see cref="DeskswapController"/>, and offers Show all windows / Resume / Exit in the tray menu.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    /// <summary>The safety-net sweep interval; window events do the real-time work (design §12).</summary>
    private const int ReconcileIntervalMs = 5000;

    /// <summary>The layout is saved at most this often, and only when it changed (design §10).</summary>
    private const int SaveIntervalMs = 2000;

    private readonly Control _dispatcher = new();
    private readonly DeskswapController _controller;
    private readonly SettingsStore _settings = new(AppPaths.Settings, AppFiles.Writer);
    private readonly StartupSwitch _startup;
    private readonly NotifyIcon _trayIcon;
    private readonly TrayIconKeeper _trayIconKeeper;
    private readonly Icon _icon;
    private readonly ToolStripMenuItem _showAllItem;
    private readonly ToolStripMenuItem _resumeItem;
    private readonly KeyboardHook _keyboardHook;
    private readonly System.Windows.Forms.Timer _reconcileTimer = new() { Interval = ReconcileIntervalMs };
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = SaveIntervalMs };
    private ShortcutMap _shortcuts;
    private readonly SessionEndWindow _sessionEnd;
    private readonly OverviewButtonWindows _overviewButton;
    private readonly OverviewRequest _overviewRequest;
    private MonitorLayout? _overviewButtonLayout;
    private Process? _watchdog;
    private SettingsHost? _settingsWindow;
    private Action? _noticeClicked;
    private bool _notified;

    /// <summary>Initializes a new instance of the <see cref="TrayApplicationContext"/> class: Deskswap starts working.</summary>
    /// <param name="startedByWindows">Whether Windows started this instance at sign-in.</param>
    /// <param name="openOverview">Whether the pinned overview button started it, so the overview opens as soon as it can.</param>
    public TrayApplicationContext(bool startedByWindows, bool openOverview)
    {
        _ = _dispatcher.Handle; // Create the handle now so the hook thread can post to the UI thread.

        _showAllItem = new ToolStripMenuItem(Strings.MenuShowAllAndPause, null, (_, _) => _controller!.Pause());
        _resumeItem = new ToolStripMenuItem(Strings.MenuResume, null, (_, _) => _controller!.Resume()) { Visible = false };
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(VersionLine) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_showAllItem);
        menu.Items.Add(_resumeItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Strings.MenuSettings, null, (_, _) => ShowSettings());
        if (!Elevation.IsElevated)
        {
            menu.Items.Add(Strings.MenuRestartAsAdministrator, null, (_, _) => RestartAsAdministrator());
        }

        menu.Items.Add(Strings.MenuExit, null, (_, _) => ExitThread());

        _icon = TrayIconArt.Create();
        _trayIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = Truncate(Strings.AppTooltip),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _trayIcon.BalloonTipClicked += (_, _) => _noticeClicked?.Invoke();
        _trayIconKeeper = new TrayIconKeeper(_trayIcon);
        if (startedByWindows)
        {
            // Windows blocks elevation for Run values, so only the task can have done that (design §6.4).
            Log.Info(Elevation.IsRaised
                ? "Started by Windows at sign-in, as administrator (by the scheduled task)."
                : "Started by Windows at sign-in.");
        }

        // Read once, before the hooks start (m4-plan §2.3).
        _settings.Load();
        _shortcuts = _settings.Current.Shortcuts.ToMap();
        if (_settings.Notice is { } notice)
        {
            Notify(notice, ToolTipIcon.Warning);
        }

        string executable = Environment.ProcessPath ?? Application.ExecutablePath;
        _startup = new StartupSwitch(new RunKeyStartup(executable), new ScheduledTaskStartup(executable, Log.Info), _settings);
        _controller = new DeskswapController { Settings = EffectiveSettings(_settings.Current) };
        _settings.Changed += (_, _) => OnSettingsChanged();
        _controller.Notify += (_, message) => Notify(message, ToolTipIcon.Info);
        _controller.PausedChanged += (_, _) => OnPausedChanged();
        _controller.OverviewOpenChanged += (_, _) => UpdateShortcutMap();
        _controller.Initialize();
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _controller.ToggleOverview();
            }
        };

        // The overview's windows are created after startup settles, so the first Win+Tab is quick.
        _dispatcher.BeginInvoke(_controller.PrewarmOverview);

        _overviewButton = new OverviewButtonWindows(_controller.ClickOverviewButton);
        _overviewRequest = new OverviewRequest(_controller.ClickOverviewButton);
        UpdateOverviewButton();
        _controller.DesktopsChanged += (_, _) =>
        {
            // Raised at every switch: only new monitors matter here.
            if (!ReferenceEquals(_overviewButtonLayout, _controller.Layout))
            {
                UpdateOverviewButton();
            }
        };
        if (openOverview)
        {
            Log.Info("Started by the pinned overview button.");
            _dispatcher.BeginInvoke(_controller.ClickOverviewButton);
        }

        _keyboardHook = new KeyboardHook(_shortcuts, action =>
        {
            long pressed = Stopwatch.GetTimestamp(); // For the log: how long a switch takes from the key (design §12).
            _dispatcher.BeginInvoke(() => _controller.Execute(action, pressed));
        });
        try
        {
            _keyboardHook.Start();
        }
        catch (Win32Exception ex)
        {
            Log.Error("Keyboard hook failed to start.", ex);
            Notify(Strings.NotifyHookFailed, ToolTipIcon.Warning);
        }

        StartWatchdog();

        _reconcileTimer.Tick += (_, _) =>
        {
            _controller.Tick();
            _trayIconKeeper.Check();
            UpdateOverviewButton(); // Windows' taskbar settings may have changed, or there was no taskbar yet.
        };
        _saveTimer.Tick += (_, _) => _controller.SaveLayout();
        _reconcileTimer.Start();
        _saveTimer.Start();

        _sessionEnd = new SessionEndWindow(_controller.OnSessionEndAsked, OnSessionEnded, OnSessionEndCancelled);
        if (SessionEndSignals.AskToBeFirst() is not 0 and int error)
        {
            Log.Info($"Could not ask to hear of a sign-out before other apps (error {error}).");
        }

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        OnPausedChanged();

        CheckStartup(startedByWindows);
    }

    private async void CheckStartup(bool startedByWindows)
    {
        var view = await _startup.CheckAsync();

        // Last, so that a notice about something that went wrong comes first; the offer then waits for the next start.
        if (_notified)
        {
            return;
        }

        if (view is { Task.Status: StartupTaskStatus.CopyGone, IsTaskAvailable: true })
        {
            Log.Info("Start as administrator: told in a tray notice that the copy the task starts is gone.");
            Notify(Strings.NotifyStartupCopyGone, ToolTipIcon.Warning, ShowSettings);
        }
        else if (_startup.TakeTrayOffer(startedByWindows))
        {
            Log.Info("Start with Windows: offered in a tray notice.");
            Notify(Strings.NotifyStartupOffer, ToolTipIcon.Info, ShowSettings);
        }
    }

    /// <summary>Shows every window if the UI thread hits an unhandled exception.</summary>
    /// <param name="exception">The exception.</param>
    public void OnUnhandledException(Exception exception)
    {
        Log.Error("Unhandled exception.", exception);
        _controller.Pause();
    }

    protected override void ExitThreadCore()
    {
        _sessionEnd.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _reconcileTimer.Stop();
        _saveTimer.Stop();
        _keyboardHook.Dispose();
        _overviewRequest.Dispose();
        _overviewButton.Dispose();
        _settingsWindow?.Dispose();
        _controller.Shutdown();
        _controller.Dispose();
        _watchdog?.Dispose();

        _trayIcon.Visible = false;
        _trayIcon.ContextMenuStrip?.Dispose();
        _trayIcon.Dispose();
        _icon.Dispose();
        _reconcileTimer.Dispose();
        _saveTimer.Dispose();
        _dispatcher.Dispose();
        base.ExitThreadCore();
    }

    /// <summary>Shows a tray notice. Windows drops it without a trace while Do Not Disturb is on.</summary>
    private void Notify(string message, ToolTipIcon icon, Action? clicked = null)
    {
        _notified = true;
        _noticeClicked = clicked;
        _trayIcon.ShowBalloonTip(5000, ProductInfo.Name, message, icon);
    }

    /// <summary>
    /// Starts Deskswap again as administrator (Windows asks first) and exits this instance, so shortcuts also work
    /// over administrator apps and their windows can be managed (design §6.4).
    /// </summary>
    private const int ErrorCancelled = 1223;

    private void RestartAsAdministrator()
    {
        if (Environment.ProcessPath is not { } executable)
        {
            return;
        }

        try
        {
            using var restarted = Process.Start(new ProcessStartInfo(
                executable,
                $"{Program.RestartSwitch} {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return; // The user said no to Windows' prompt; keep running as is.
        }
        catch (Win32Exception ex)
        {
            Log.Error("Could not restart as administrator.", ex);
            return;
        }

        Log.Info("Restarting as administrator.");
        ExitThread();
    }

    private static string VersionLine => $"{ProductInfo.Name} {Application.ProductVersion.Split('+')[0]}";

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsHost(
                CreateSettingsText(),
                () => _settings.Current,
                _settings.Update,
                _controller,
                _startup,
                new ShortcutKeys(_keyboardHook, _dispatcher),
                () => WindowsSettingsPage.Open(WindowsSettingsPage.Taskbar),
                _icon.Handle);
            _controller.SettingsWindow = () => _settingsWindow.Handle;
            _settingsWindow.Activated += (_, _) => _controller.NoteInFront(_settingsWindow.Handle);
            _controller.DesktopsChanged += (_, _) => _settingsWindow.RefreshDesktops();
            _controller.PausedChanged += (_, _) => _settingsWindow.RefreshDesktops();
            _settingsWindow.Measured += (_, line) => Log.Info(line);
        }

        if (!_settingsWindow.IsOpen)
        {
            _controller.PictureDesktopsForSettings();
        }

        _settingsWindow.Show(_settings.Notice);
    }

    private static SettingsText CreateSettingsText() => new()
    {
        Title = Strings.SettingsTitle,
        Pages = Strings.SettingsPages,
        General = Strings.SettingsGeneral,
        Shortcuts = Strings.SettingsShortcuts,
        ShortcutsPage = ShortcutKeys.CreateText(),
        About = Strings.SettingsAbout,
        Version = VersionLine,
        Tagline = Strings.SettingsTagline,
        On = Strings.SettingsOn,
        Off = Strings.SettingsOff,
        ToggleSwitch = Strings.SettingsToggleSwitch,
        Desktops = Strings.SettingsDesktops,
        AllDesktops = Strings.SettingsAllDesktops,
        MonitorsHint = Strings.SettingsMonitorsHint,
        OneMonitorHint = Strings.SettingsOneMonitorHint,
        PausedHint = Strings.SettingsPausedHint,
        MoveEarlier = Strings.SettingsMoveEarlier,
        MoveLater = Strings.SettingsMoveLater,
        ManageDesktops = Strings.SettingsManageDesktops,
        DesktopsNow = Strings.SettingsDesktopsNow,
        ShowDesktop = Strings.SettingsShowDesktop,
        ShowOn = Strings.SettingsShowOn,
        ChooseFor = Strings.SettingsChooseFor,
        NameOf = Strings.SettingsNameOf,
        MoreFor = Strings.SettingsMoreFor,
        NowShowing = Strings.SettingsNowShowing,
        TradedPlaces = Strings.SettingsTradedPlaces,
        NewDesktop = Strings.OverviewNewDesktop,
        Rename = Strings.OverviewRename,
        Remove = Strings.OverviewRemove,
        ShownOn = Strings.ShownOn,
        DesktopNumber = Strings.DesktopNumber,
        CountWindows = Strings.WindowCount,
        DesktopsSection = Strings.SettingsDesktopsSection,
        Slide = Strings.SettingsSlide,
        SlideDetail = Strings.SettingsSlideDetail,
        Minimized = Strings.SettingsMinimized,
        MinimizedDetail = Strings.SettingsMinimizedDetail,
        MinimizedLastContent = Strings.SettingsMinimizedLastContent,
        MinimizedAppIcon = Strings.SettingsMinimizedAppIcon,
        OverviewButton = Strings.SettingsOverviewButton,
        OverviewButtonDetail = Strings.SettingsOverviewButtonDetail,
        TaskView = Strings.SettingsTaskView,
        TaskViewDetail = Strings.SettingsTaskViewDetail,
        OpenTaskbarSettings = Strings.SettingsOpenTaskbarSettings,
        RestartSection = Strings.SettingsRestartSection,
        Startup = Strings.SettingsStartup,
        StartupDetail = Strings.SettingsStartupDetail,
        StartupOffInWindows = Strings.SettingsStartupOffInWindows,
        StartupOtherCopy = Strings.SettingsStartupOtherCopy,
        StartupAdmin = Strings.SettingsStartupAdmin,
        StartupAdminDetail = Strings.SettingsStartupAdminDetail,
        StartupAdminFolder = Strings.SettingsStartupAdminFolder,
        StartupAdminChanged = Strings.SettingsStartupAdminChanged,
        StartupAdminCopyGone = Strings.SettingsStartupAdminCopyGone,
        StartupAdminUnknown = Strings.SettingsStartupAdminUnknown,
        StartupAdminDeclined = Strings.SettingsStartupAdminDeclined,
        StartupAdminFailed = Strings.SettingsStartupAdminFailed,
        OpenStartupApps = Strings.SettingsOpenStartupApps,
        StartupOffer = Strings.SettingsStartupOffer,
        StartupOfferDetail = Strings.SettingsStartupOfferDetail,
        TurnOn = Strings.SettingsTurnOn,
        NotNow = Strings.SettingsNotNow,
        Restore = Strings.SettingsRestore,
        RestoreDetail = Strings.SettingsRestoreDetail,
        RestorePeriod = Strings.SettingsRestorePeriod,
        RestorePeriodDetail = Strings.SettingsRestorePeriodDetail,
        FormatPeriod = Strings.Period,
    };

    private static string Truncate(string text) => text.Length <= 63 ? text : text[..62] + "…";

    private void StartWatchdog()
    {
        if (Environment.ProcessPath is not { } executable)
        {
            return;
        }

        try
        {
            _watchdog = Watchdog.Start(executable, AppPaths.Journal);
        }
        catch (Win32Exception ex)
        {
            Log.Error("Could not start the watchdog.", ex);
        }
    }

    private void OnPausedChanged()
    {
        bool paused = _controller.IsPaused;

        // While paused, only the pause toggle stays active so it can resume; every other key passes through.
        UpdateShortcutMap();
        _showAllItem.Visible = !paused;
        _resumeItem.Visible = paused;
        _trayIcon.Text = Truncate(paused ? Strings.AppTooltipPaused : Strings.AppTooltip);
    }

    /// <summary>
    /// While paused, only the pause toggle stays active so it can resume; while the overview is open, Esc closes it.
    /// </summary>
    private void UpdateShortcutMap() => _keyboardHook.SetMap(
        _controller.IsPaused ? _shortcuts.Only(ShortcutCommand.TogglePause)
        : _controller.IsOverviewOpen ? _shortcuts.WhileOverviewOpen()
        : _shortcuts);

    /// <summary>
    /// The settings the controller runs with: the saved ones, except that <c>DESKSWAP_SLIDE_ANIMATION=off</c> turns the
    /// slide off for measurements without changing the file.
    /// </summary>
    private static DeskswapSettings EffectiveSettings(DeskswapSettings saved) =>
        string.Equals(Environment.GetEnvironmentVariable("DESKSWAP_SLIDE_ANIMATION"), "off", StringComparison.OrdinalIgnoreCase)
            ? saved with { SlideAnimation = false }
            : saved;

    private void OnSettingsChanged()
    {
        _controller.Settings = EffectiveSettings(_settings.Current);
        _shortcuts = _settings.Current.Shortcuts.ToMap();
        UpdateShortcutMap();
        UpdateOverviewButton();
    }

    private void UpdateOverviewButton()
    {
        _overviewButtonLayout = _controller.Layout;
        _overviewButton.Update(_settings.Current.OverviewButton, _overviewButtonLayout);
    }

    // The controller waits for the displays to settle before acting (design §4).
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _dispatcher.BeginInvoke(_controller.OnDisplaysChanged);

    // The Restart Manager waits for the app to exit by itself; Windows may also end it before it gets that far.
    private void OnSessionEnded(string reason)
    {
        _controller.OnSessionEnded(reason);
        _dispatcher.BeginInvoke(ExitThread);
    }

    private void OnSessionEndCancelled()
    {
        if (_controller.OnSessionEndCancelled())
        {
            _dispatcher.BeginInvoke(_controller.ResumeAfterSessionEnd);
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon or SessionSwitchReason.ConsoleConnect)
        {
            // Key releases are missed while the session is locked.
            _keyboardHook.ResetKeyState();
        }
    }
}

/// <summary>Draws the tray icon, Deskswap's mark: four desktops in the first four desktop colors (docs/design-language.md).</summary>
internal static class TrayIconArt
{
    public static Icon Create()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for (int i = 0; i < 4; i++)
            {
                // The dark theme's colors: they show on light and dark taskbars alike.
                var (red, green, blue) = DesktopPalette.ColorOf(i + 1, onDark: true);
                using var brush = new SolidBrush(Color.FromArgb(red, green, blue));
                using var tile = new System.Drawing.Drawing2D.GraphicsPath();
                tile.AddRoundedRectangle(new Rectangle(1 + (i % 2 * 16), 4 + (i / 2 * 13), 14, 11), new Size(5, 5));
                graphics.FillPath(brush, tile);
            }
        }

        nint handle = bitmap.GetHicon();
        using var temporary = Icon.FromHandle(handle);
        var icon = (Icon)temporary.Clone();
        NativeIcons.Destroy(handle);
        return icon;
    }
}

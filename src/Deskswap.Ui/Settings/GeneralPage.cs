using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The General page: the desktops at a glance, the slide, minimized windows in the overview, starting with Windows, and
/// windows after a restart.
/// </summary>
internal sealed class GeneralPage : SettingsPage, IShowsDesktops
{
    private readonly SettingsText _text;
    private readonly IStartWithWindows _startup;
    private readonly ToggleSwitch _startupSwitch;
    private readonly Button _openStartupApps;
    private readonly TextBlock _startupDetail;
    private readonly ToggleSwitch _adminSwitch;
    private readonly TextBlock _adminDetail;
    private readonly UIElement _adminCard;
    private bool _showingStartup;
    private bool _changingStartup;
    private int _changes;
    private StartupView? _afterChange;
    private readonly IDesktopActions _desktops;
    private readonly DesktopsRow _row;

    /// <summary>Initializes a new instance of the <see cref="GeneralPage"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="current">Reads the current settings.</param>
    /// <param name="update">Applies and saves changed settings.</param>
    /// <param name="desktops">Reads where the desktops are.</param>
    /// <param name="startup">Turns starting with Windows on and off.</param>
    /// <param name="openDesktops">Opens the Desktops page.</param>
    /// <param name="openTaskbarSettings">Opens Windows' taskbar settings.</param>
    /// <param name="notice">What went wrong with the settings file, if anything.</param>
    public GeneralPage(
        SettingsText text,
        Func<DeskswapSettings> current,
        Action<DeskswapSettings> update,
        IDesktopActions desktops,
        IStartWithWindows startup,
        Action openDesktops,
        Action openTaskbarSettings,
        string? notice)
        : base(text.General)
    {
        if (notice is not null)
        {
            AddWarning(notice);
        }

        _text = text;
        _desktops = desktops;
        _startup = startup;
        _row = new DesktopsRow(text, Text(text.DesktopsNow, 14, FontWeights.Normal), Detail(string.Empty), openDesktops);
        RefreshDesktops();

        var settings = current();
        AddSection(text.DesktopsSection);
        Children.Add(Card(_row, "HeroBackgroundBrush"));
        AddRow(Icons.Slide, text.Slide, text.SlideDetail, Switch(settings.SlideAnimation, on => update(current() with { SlideAnimation = on })));
        AddRow(
            Icons.MinimizedWindow,
            text.Minimized,
            text.MinimizedDetail,
            Choice(
                [(MinimizedWindowPreview.LastContent, text.MinimizedLastContent), (MinimizedWindowPreview.AppIcon, text.MinimizedAppIcon)],
                settings.MinimizedWindows,
                preview => update(current() with { MinimizedWindows = preview })));
        AddRow(Icons.Taskbar, text.OverviewButton, text.OverviewButtonDetail, Switch(settings.OverviewButton, on => update(current() with { OverviewButton = on })));
        var openTaskbar = new Button { Content = text.OpenTaskbarSettings, Padding = new Thickness(12, 5, 12, 6) };
        openTaskbar.Click += (_, _) => openTaskbarSettings();
        AddRow(Icons.AppWindows, text.TaskView, text.TaskViewDetail, (FrameworkElement)openTaskbar);
        AutomationProperties.SetHelpText(openTaskbar, text.TaskViewDetail); // Its name is what is on it.

        AddSection(text.RestartSection);
        _startupSwitch = Switch(false, on =>
        {
            if (!_showingStartup)
            {
                ChangeStartup(startup.SwitchAsync(on));
            }
        });
        AutomationProperties.SetName(_startupSwitch, text.Startup);
        _openStartupApps = new Button { Content = text.OpenStartupApps, Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 0, 16, 0) };
        _openStartupApps.Click += (_, _) => startup.OpenWindowsPage();
        _startupDetail = AddRow(
            Icons.Power,
            text.Startup,
            text.StartupDetail,
            new StackPanel { Orientation = Orientation.Horizontal, Children = { _openStartupApps, _startupSwitch } });
        _adminSwitch = Switch(false, on =>
        {
            if (!_showingStartup)
            {
                ChangeStartup(startup.SwitchTaskAsync(on));
            }
        });
        _adminDetail = AddRow(Icons.Shield, text.StartupAdmin, text.StartupAdminDetail, _adminSwitch);
        _adminCard = Children[^1];
        _adminCard.Visibility = Visibility.Collapsed; // Until it is known that this user can have it.
        if (startup.Last is { } last)
        {
            ShowStartup(last);
        }

        RefreshStartup();

        // Coming back to the window refreshes it at once, but Windows doesn't always say so: a window that opened without
        // getting the foreground isn't activated when it is clicked later. The two windows may also be side by side.
        var recheck = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        recheck.Tick += (_, _) => RefreshStartup();
        IsVisibleChanged += (_, _) => recheck.IsEnabled = IsVisible;

        var period = Choice(
            [.. RestorePeriods.Offered(settings.RestorePeriod).Select(p => (p, text.FormatPeriod(p)))],
            settings.RestorePeriod,
            chosen => update(current() with { RestorePeriod = chosen }));
        period.IsEnabled = settings.RestoreWindows;
        AddRow(Icons.Return, text.Restore, text.RestoreDetail, Switch(settings.RestoreWindows, on =>
        {
            period.IsEnabled = on;
            update(current() with { RestoreWindows = on });
        }));
        AddRow(Icons.Clock, text.RestorePeriod, text.RestorePeriodDetail, period);

        ToggleSwitch Switch(bool on, Action<bool> changed)
        {
            var toggle = new ToggleSwitch(text) { IsChecked = on };
            toggle.Checked += (_, _) => changed(true);
            toggle.Unchecked += (_, _) => changed(false);
            return toggle;
        }
    }

    /// <inheritdoc/>
    public void RefreshDesktops() => _row.Update(_desktops.Read());

    /// <summary>Shows whether Windows starts Deskswap now: its own Startup apps page may have changed it.</summary>
    public async void RefreshStartup()
    {
        if (_changingStartup)
        {
            return;
        }

        int changes = _changes;
        var view = await _startup.ReadAsync();
        if (changes != _changes)
        {
            return; // Read before a change.
        }

        // How the last change ended stays on the page until something else changes.
        ShowStartup(_afterChange is { } after && view with { LastChange = after.LastChange } == after ? after : view);
    }

    /// <summary>Waits for a change, which may be waiting for the user's answer to Windows' question, and shows what is true then.</summary>
    private async void ChangeStartup(Task<StartupView> change)
    {
        _changes++;
        _changingStartup = true;
        var focused = _adminSwitch.IsKeyboardFocused ? _adminSwitch : _startupSwitch.IsKeyboardFocused ? _startupSwitch : null;
        _startupSwitch.IsEnabled = _adminSwitch.IsEnabled = false;
        var view = await change;
        _changingStartup = false;
        _afterChange = view;
        ShowStartup(view);
        focused?.Focus(); // Disabled, it lost the keyboard.
    }

    private void ShowStartup(StartupView view)
    {
        var state = view.Any;

        // Off in Windows can only be undone there, so the switch is only shown and a button leads to that page.
        bool offInWindows = state.Status == StartupStatus.OffInWindows;
        _showingStartup = true;
        _startupSwitch.IsChecked = state.Status == StartupStatus.On;
        _adminSwitch.IsChecked = view.IsTaskOn;
        _showingStartup = false;
        _startupSwitch.IsEnabled = !offInWindows;
        _openStartupApps.Visibility = offInWindows ? Visibility.Visible : Visibility.Collapsed;
        _startupDetail.Text = offInWindows ? _text.StartupOffInWindows
            : state.OtherCopy is { } other ? _text.StartupOtherCopy(other)
            : _text.StartupDetail;
        AutomationProperties.SetHelpText(_startupSwitch, _startupDetail.Text);
        AutomationProperties.SetHelpText(_openStartupApps, _startupDetail.Text);

        _adminSwitch.IsEnabled = true;
        _adminCard.Visibility = view.ShowsTask ? Visibility.Visible : Visibility.Collapsed;
        string admin = view.Message switch
        {
            StartupTaskMessage.OtherCopy => _text.StartupOtherCopy(view.Task.OtherCopy!),
            StartupTaskMessage.Changed => _text.StartupAdminChanged,
            StartupTaskMessage.CopyGone => _text.StartupAdminCopyGone(view.Task.OtherCopy!),
            StartupTaskMessage.Unknown => _text.StartupAdminUnknown,
            StartupTaskMessage.Declined => _text.StartupAdminDeclined,
            StartupTaskMessage.Failed => _text.StartupAdminFailed,
            _ => _text.StartupAdminDetail,
        };
        _adminDetail.Text = view.CanBeTamperedWith ? admin + "\n" + _text.StartupAdminFolder : admin;
        AutomationProperties.SetHelpText(_adminSwitch, _adminDetail.Text);
    }

    private static ComboBox Choice<T>((T Value, string Name)[] options, T chosen, Action<T> changed)
    {
        var box = new ComboBox { MinWidth = 170 };
        foreach (var (_, name) in options)
        {
            box.Items.Add(name);
        }

        box.SelectedIndex = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, chosen));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                changed(options[box.SelectedIndex].Value);
            }
        };
        return box;
    }
}

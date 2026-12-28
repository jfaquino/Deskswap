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
    private bool _showingStartup;
    private readonly IDesktopActions _desktops;
    private readonly DesktopsRow _row;

    /// <summary>Initializes a new instance of the <see cref="GeneralPage"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="current">Reads the current settings.</param>
    /// <param name="update">Applies and saves changed settings.</param>
    /// <param name="desktops">Reads where the desktops are.</param>
    /// <param name="startup">Turns starting with Windows on and off.</param>
    /// <param name="openDesktops">Opens the Desktops page.</param>
    /// <param name="notice">What went wrong with the settings file, if anything.</param>
    public GeneralPage(SettingsText text, Func<DeskswapSettings> current, Action<DeskswapSettings> update, IDesktopActions desktops, IStartWithWindows startup, Action openDesktops, string? notice)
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

        AddSection(text.RestartSection);
        _startupSwitch = Switch(false, on =>
        {
            if (!_showingStartup)
            {
                ShowStartup(startup.Switch(on));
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
        Children.Add(Detail(text.RestoreLater));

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
    public void RefreshStartup() => ShowStartup(_startup.Read());

    private void ShowStartup(StartupState state)
    {
        // Off in Windows can only be undone there, so the switch is only shown and a button leads to that page.
        bool offInWindows = state.Status == StartupStatus.OffInWindows;
        _showingStartup = true;
        _startupSwitch.IsChecked = state.Status == StartupStatus.On;
        _showingStartup = false;
        _startupSwitch.IsEnabled = !offInWindows;
        _openStartupApps.Visibility = offInWindows ? Visibility.Visible : Visibility.Collapsed;
        _startupDetail.Text = offInWindows ? _text.StartupOffInWindows
            : state.OtherCopy is { } other ? _text.StartupOtherCopy(other)
            : _text.StartupDetail;
        AutomationProperties.SetHelpText(_startupSwitch, _startupDetail.Text);
        AutomationProperties.SetHelpText(_openStartupApps, _startupDetail.Text);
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

using System.Windows;
using System.Windows.Controls;
using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The General page: the desktops at a glance, the slide, minimized windows in the overview, and windows after a restart.
/// </summary>
internal sealed class GeneralPage : SettingsPage, IShowsDesktops
{
    private readonly IDesktopActions _desktops;
    private readonly DesktopsRow _row;

    /// <summary>Initializes a new instance of the <see cref="GeneralPage"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="current">Reads the current settings.</param>
    /// <param name="update">Applies and saves changed settings.</param>
    /// <param name="desktops">Reads where the desktops are.</param>
    /// <param name="openDesktops">Opens the Desktops page.</param>
    /// <param name="notice">What went wrong with the settings file, if anything.</param>
    public GeneralPage(SettingsText text, Func<DeskswapSettings> current, Action<DeskswapSettings> update, IDesktopActions desktops, Action openDesktops, string? notice)
        : base(text.General)
    {
        if (notice is not null)
        {
            AddWarning(notice);
        }

        _desktops = desktops;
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

using System.Windows;
using System.Windows.Controls;
using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The desktops at a glance, on the General page: the monitors in the colors of the desktops they show, those desktops'
/// names, and the way to the Desktops page.
/// </summary>
internal sealed class DesktopsRow : Grid
{
    private readonly SettingsText _text;
    private readonly Canvas _map = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _names;

    /// <summary>Initializes a new instance of the <see cref="DesktopsRow"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="title">The row's title.</param>
    /// <param name="names">Where the names of the desktops go.</param>
    /// <param name="open">Opens the Desktops page.</param>
    public DesktopsRow(SettingsText text, TextBlock title, TextBlock names, Action open)
    {
        _text = text;
        _names = names;
        var button = new Button { Content = text.ManageDesktops, Padding = new Thickness(12, 5, 12, 6), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => open();
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Children = { title, names } };
        SetColumn(words, 1);
        SetColumn(button, 2);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SettingsPage.StackWhenNarrow(this, button);
        Children.Add(_map);
        Children.Add(words);
        Children.Add(button);
    }

    /// <summary>Shows where the desktops are.</summary>
    /// <param name="state">The state.</param>
    public void Update(DesktopsState state)
    {
        _map.Children.Clear();
        var places = ScreenMap.Fit([.. state.Monitors.Select(m => m.Bounds)], 120, 44);
        foreach (var (place, monitor) in places.Zip(state.Monitors))
        {
            var tile = DesktopPicture.Chip(state.ShownOn(monitor).Number);
            tile.MinWidth = 0;
            tile.Padding = default;
            tile.Width = Math.Max(1, place.Width - 3);
            tile.Height = Math.Max(1, place.Height - 3);
            Canvas.SetLeft(tile, place.Left);
            Canvas.SetTop(tile, place.Top);
            _map.Children.Add(tile);
        }

        _map.Width = places.Max(p => p.Left + p.Width);
        _map.Height = places.Max(p => p.Top + p.Height);
        _names.Text = string.Join(" · ", state.Monitors.Select(m => _text.NowShowing(m.Label, state.ShownOn(m).Title)));
    }
}

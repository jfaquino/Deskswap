using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Deskswap.Core;
using Deskswap.Core.Input;

namespace Deskswap.Ui.Settings;

/// <summary>The Shortcuts page (design §6.1): every command with its chords, in groups, and help on what can get in their way.</summary>
internal sealed class ShortcutsPage : SettingsPage
{
    private readonly ShortcutsText _text;
    private readonly IShortcutKeys _keys;
    private readonly Func<ShortcutBindings> _current;
    private readonly Action<ShortcutBindings> _apply;
    private readonly List<ShortcutRow> _rows = [];
    private readonly Button _resetAll;
    private ShortcutBindings? _beforeReset;

    /// <summary>Initializes a new instance of the <see cref="ShortcutsPage"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="current">Reads the current settings.</param>
    /// <param name="update">Applies and saves changed settings.</param>
    /// <param name="keys">The keyboard.</param>
    public ShortcutsPage(SettingsText text, Func<DeskswapSettings> current, Action<DeskswapSettings> update, IShortcutKeys keys)
        : base(text.Shortcuts)
    {
        _text = text.ShortcutsPage;
        _keys = keys;
        _current = () => current().Shortcuts;
        _apply = shortcuts => update(current() with { Shortcuts = shortcuts });

        var hint = Detail(_text.Hint);
        hint.VerticalAlignment = VerticalAlignment.Center;
        _resetAll = new Button { Padding = new Thickness(12, 5, 12, 6) };
        _resetAll.Click += (_, _) => ResetAll();
        Grid.SetColumn(_resetAll, 2);
        var top = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
            Children = { hint, _resetAll },
        };
        Grid.SetColumn(hint, 1);
        StackWhenNarrow(top, _resetAll);
        Children.Add(top);
        ShowResetAll();

        AddGroup(_text.SwitchGroup, ShortcutCommand.PreviousDesktop, ShortcutCommand.NextDesktop, ShortcutCommand.GoToDesktop);
        AddGroup(
            _text.MoveGroup,
            ShortcutCommand.MoveWindowToPreviousDesktop,
            ShortcutCommand.MoveWindowToNextDesktop,
            ShortcutCommand.MoveWindowToDesktop,
            ShortcutCommand.TogglePinWindow);
        AddGroup(_text.DesktopsGroup, ShortcutCommand.AddDesktop, ShortcutCommand.RemoveDesktop);
        AddGroup(_text.OverviewGroup, ShortcutCommand.ToggleOverview, ShortcutCommand.ToggleAppWindows);
        AddGroup(_text.SafetyGroup, ShortcutCommand.TogglePause);

        AddSection(_text.HelpSection);
        AddHelp(Icons.Touchpad, 1, _text.Touchpad, _text.TouchpadDetail);
        AddHelp(Icons.Keyboard, 2, _text.OtherTools, _text.OtherToolsDetail);
        AddHelp(Icons.Lock, 3, _text.Reserved, _text.ReservedDetail);
    }

    private static Geometry IconOf(ShortcutCommand command) => command switch
    {
        ShortcutCommand.PreviousDesktop => Icons.ChevronLeft,
        ShortcutCommand.NextDesktop => Icons.ChevronRight,
        ShortcutCommand.MoveWindowToPreviousDesktop => Icons.MoveLeft,
        ShortcutCommand.MoveWindowToNextDesktop => Icons.MoveRight,
        ShortcutCommand.TogglePinWindow => Icons.Pin,
        ShortcutCommand.AddDesktop => Icons.AddDesktop,
        ShortcutCommand.RemoveDesktop => Icons.RemoveDesktop,
        ShortcutCommand.ToggleOverview => Icons.Overview,
        ShortcutCommand.ToggleAppWindows => Icons.AppWindows,
        ShortcutCommand.TogglePause => Icons.Pause,
        _ => Icons.Keyboard,
    };

    /// <summary>Adds a card with a row for each action of some commands.</summary>
    private void AddGroup(string title, params ShortcutCommand[] commands)
    {
        AddSection(title);
        var rows = new StackPanel();
        int color = 0;
        foreach (var action in commands.SelectMany(command => _current().All.Where(binding => binding.Action.Command == command).Select(binding => binding.Action)))
        {
            if (rows.Children.Count > 0)
            {
                var line = new Border { Height = 1 };
                line.SetResourceReference(Border.BackgroundProperty, "CardStrokeColorDefaultBrush");
                rows.Children.Add(line);
            }

            var row = new ShortcutRow(_text, _keys, _current, Change, action, action.Argument > 0 ? DesktopTile(action.Argument) : IconTile(IconOf(action.Command), ++color));
            _rows.Add(row);
            rows.Children.Add(row);
        }

        var card = Card(rows, "CardBackgroundFillColorDefaultBrush");
        card.Padding = default;
        Children.Add(card);
    }

    /// <summary>Makes a tile in a desktop's color with its number, as big as an icon's.</summary>
    private static Border DesktopTile(int number)
    {
        var tile = DesktopPicture.Chip(number);
        tile.Width = tile.Height = 36;
        tile.CornerRadius = new CornerRadius(8);
        ((TextBlock)tile.Child).FontSize = 15;
        return tile;
    }

    private void AddHelp(Geometry icon, int color, string title, string detail)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Children = { Text(title, 14, FontWeights.Normal), Detail(detail) } };
        Grid.SetColumn(words, 1);
        Children.Add(Card(
            new Grid
            {
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
                Children = { IconTile(icon, color), words },
            },
            "CardBackgroundFillColorDefaultBrush"));
    }

    private void Change(ShortcutBindings shortcuts)
    {
        _beforeReset = null;
        _apply(shortcuts);
        ShowResetAll();
    }

    /// <summary>Goes back to the defaults; until something else changes, the same button undoes it.</summary>
    private void ResetAll()
    {
        var before = _beforeReset is null ? _current() : null;
        _apply(_beforeReset ?? ShortcutEditor.ResetAll(_current()));
        _beforeReset = before;
        foreach (var row in _rows)
        {
            row.Refresh();
        }

        ShowResetAll();
    }

    private void ShowResetAll()
    {
        _resetAll.Content = _beforeReset is null ? _text.ResetAll : _text.UndoResetAll;
        AutomationProperties.SetName(_resetAll, (string)_resetAll.Content);
        _resetAll.IsEnabled = _beforeReset is not null || _current().All.Any(binding => !ShortcutEditor.IsDefault(_current(), binding.Action));
    }
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Deskswap.Core.Input;

namespace Deskswap.Ui.Settings;

/// <summary>
/// One command on the Shortcuts page: its name, and its chords with what is known about each. Clicking a chord records
/// another in its place; the buttons on the right add one or go back to the default.
/// </summary>
internal sealed class ShortcutRow : Grid
{
    /// <summary>The row's width, in DIPs, under which the chords go below the name.</summary>
    private const double NarrowWidth = 600;

    private const double NameWidth = 230;

    private readonly ShortcutsText _text;
    private readonly IShortcutKeys _keys;
    private readonly Func<ShortcutBindings> _current;
    private readonly Action<ShortcutBindings> _update;
    private readonly ShortcutAction _action;
    private readonly string _name;
    private readonly StackPanel _chords = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _message;
    private readonly Button _add;
    private readonly Button _reset;

    /// <summary>Initializes a new instance of the <see cref="ShortcutRow"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="keys">The keyboard.</param>
    /// <param name="current">Reads the shortcuts.</param>
    /// <param name="update">Applies and saves changed shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <param name="mark">Its icon, or the number of the desktop it is for.</param>
    public ShortcutRow(ShortcutsText text, IShortcutKeys keys, Func<ShortcutBindings> current, Action<ShortcutBindings> update, ShortcutAction action, FrameworkElement mark)
    {
        _text = text;
        _keys = keys;
        _current = current;
        _update = update;
        _action = action;
        _name = text.Command(action);
        MinHeight = 52;
        Margin = new Thickness(16, 8, 12, 8);

        _add = IconButton(Icons.Plus, text.AddTo(_name));
        _add.Click += (_, _) => Record(replacing: null);
        _reset = IconButton(Icons.Return, text.Reset(_name));
        _reset.Click += (_, _) => Reset();
        _message = SettingsPage.Text(string.Empty, 12, FontWeights.Normal);
        _message.Margin = new Thickness(0, 2, 0, 2);
        _message.Visibility = Visibility.Collapsed;

        var name = SettingsPage.Text(_name, 14, FontWeights.Normal);
        name.VerticalAlignment = VerticalAlignment.Center;
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _chords, _message } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Children = { _reset, _add } };
        mark.VerticalAlignment = VerticalAlignment.Center;
        var nameColumn = new ColumnDefinition { Width = new GridLength(NameWidth) };
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(nameColumn);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetColumn(name, 1);
        SetColumn(middle, 2);
        SetColumn(buttons, 3);
        name.Margin = new Thickness(16, 0, 12, 0);
        Children.Add(mark);
        Children.Add(name);
        Children.Add(middle);
        Children.Add(buttons);
        SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < NarrowWidth;
            nameColumn.Width = narrow ? new GridLength(0, GridUnitType.Auto) : new GridLength(NameWidth);
            SetColumnSpan(name, narrow ? 2 : 1);
            SetColumn(middle, narrow ? 1 : 2);
            SetColumnSpan(middle, narrow ? 3 : 1);
            SetRow(middle, narrow ? 1 : 0);
            middle.Margin = narrow ? new Thickness(16, 6, 0, 0) : default;
        };
        Refresh();
    }

    /// <summary>Shows the command's chords as they are now.</summary>
    public void Refresh()
    {
        Say(null);
        ShowChords(recorder: null, replacing: null);
    }

    private void ShowChords(ShortcutRecorder? recorder, KeyChord? replacing)
    {
        var bindings = _current();
        var chords = bindings.Find(_action)?.Keys.ToArray() ?? [];
        _chords.Children.Clear();
        foreach (var chord in chords)
        {
            _chords.Children.Add(recorder is not null && chord == replacing ? recorder : ChordLine(bindings, chord));
        }

        if (recorder is not null && replacing is null)
        {
            _chords.Children.Add(recorder);
        }
        else if (chords.Length == 0)
        {
            _chords.Children.Add(SettingsPage.Detail(_text.NoShortcut));
        }

        _reset.Visibility = ShortcutEditor.IsDefault(bindings, _action) ? Visibility.Collapsed : Visibility.Visible;
    }

    private Grid ChordLine(ShortcutBindings bindings, KeyChord chord)
    {
        string spoken = _text.Write(chord, spoken: true);
        var caps = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (string key in _text.Modifiers(chord.Modifiers).Append(_text.Key(chord.VirtualKey)))
        {
            caps.Children.Add(KeyCap(key));
        }

        var status = StatusText(ShortcutEditor.StatusOf(bindings, _action, chord, _keys.IsRegistered(chord)));
        var change = new Button { Content = caps, Tag = chord, VerticalAlignment = VerticalAlignment.Center, ToolTip = _text.Change(_text.Write(chord), _name) };
        change.SetResourceReference(StyleProperty, "BareButton");
        AutomationProperties.SetName(change, _text.Change(spoken, _name));
        AutomationProperties.SetHelpText(change, status.Text);
        change.Click += (_, _) => Record(chord);

        var remove = new Button { Content = Mark(Icons.Close, 14), Width = 24, Height = 24, ToolTip = _text.Remove(_text.Write(chord), _name) };
        remove.SetResourceReference(StyleProperty, "BareButton");
        AutomationProperties.SetName(remove, _text.Remove(spoken, _name));
        remove.Click += (_, _) => Remove(chord);

        SetColumn(remove, 1);
        SetColumn(status, 2);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(8, 0, 0, 0);
        return new Grid
        {
            Margin = new Thickness(0, 2, 0, 2),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            Children = { change, remove, status },
        };
    }

    private TextBlock StatusText(ShortcutStatus status)
    {
        var block = SettingsPage.Detail(status switch
        {
            ShortcutStatus.ReplacesWindows => _text.ReplacesWindows,
            ShortcutStatus.UsedByAnotherApp => _text.UsedByAnotherApp,
            ShortcutStatus.DoesNotWork => _text.DoesNotWork,
            _ => string.Empty,
        });
        if (status is ShortcutStatus.UsedByAnotherApp or ShortcutStatus.DoesNotWork)
        {
            block.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        }

        return block;
    }

    private void Record(KeyChord? replacing)
    {
        Say(null);
        string name = replacing is { } old ? _text.Change(_text.Write(old, spoken: true), _name) : _text.AddTo(_name);
        var recorder = new ShortcutRecorder(_text, _keys, name) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2) };
        recorder.Pressed += (_, chord) => Take(recorder, chord, replacing);
        recorder.Cancelled += (_, byUser) => OnCancelled(recorder, replacing, byUser);
        ShowChords(recorder, replacing);
        recorder.UpdateLayout();
        recorder.Focus();
    }

    private void OnCancelled(ShortcutRecorder recorder, KeyChord? replacing, bool byUser)
    {
        var window = Window.GetWindow(this);
        if (byUser)
        {
            TakeAway();
            Focus(replacing);
        }
        else if (window is { IsActive: true } && Mouse.LeftButton == MouseButtonState.Pressed)
        {
            // The rows would move under the pointer, and the click that ended this would miss what it was meant for.
            window.PreviewMouseLeftButtonUp += OnReleased;
        }
        else
        {
            TakeAway();
            if (window is { IsActive: false })
            {
                FocusManager.SetFocusedElement(window, _add); // Where the keyboard is when the user comes back.
            }
        }

        void OnReleased(object sender, MouseButtonEventArgs e)
        {
            window.PreviewMouseLeftButtonUp -= OnReleased;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, TakeAway);
        }

        void TakeAway()
        {
            if (_chords.Children.Contains(recorder))
            {
                Refresh();
            }
        }
    }

    private void Take(ShortcutRecorder recorder, KeyChord chord, KeyChord? replacing)
    {
        var refusal = ShortcutEditor.Check(_current(), _action, chord, out var usedBy);
        if (refusal == ShortcutRefusal.AlreadyHere && chord == replacing)
        {
            recorder.Finish(); // The same one again: nothing to change.
            Refresh();
            Focus(chord);
            return;
        }

        if (refusal != ShortcutRefusal.None)
        {
            // It keeps waiting, so another can be tried at once.
            string keys = _text.Write(chord);
            Say(refusal switch
            {
                ShortcutRefusal.KeptByWindows => _text.KeptByWindows(keys),
                ShortcutRefusal.AlreadyHere => _text.AlreadyHere(keys),
                ShortcutRefusal.UsedByCommand => _text.UsedByCommand(keys, _text.Command(usedBy)),
                _ => _text.NeedsModifier,
            });
            return;
        }

        recorder.Finish();
        _update(ShortcutEditor.Put(_current(), _action, chord, replacing));
        Refresh();
        Focus(chord);
        Announce(_text.Saved(_text.Write(chord, spoken: true)));
    }

    private void Remove(KeyChord chord)
    {
        var bindings = _current();
        if (!ShortcutEditor.CanRemove(bindings, _action, chord))
        {
            Say(_text.PauseNeedsOne);
            return;
        }

        _update(ShortcutEditor.Remove(bindings, _action, chord));
        Refresh();
        _add.Focus();
        Announce(_text.Removed(_text.Write(chord, spoken: true)));
    }

    private void Reset()
    {
        var bindings = _current();
        if (ShortcutEditor.BlocksReset(bindings, _action) is { } blocked)
        {
            Say(_text.UsedByCommand(_text.Write(blocked.Chord), _text.Command(blocked.Owner)));
            return;
        }

        _update(ShortcutEditor.Reset(bindings, _action));
        Refresh();
        _add.Focus();
        Announce(_text.WasReset);
    }

    /// <summary>Gives the keyboard to a chord, or to the button that adds one.</summary>
    private void Focus(KeyChord? chord)
    {
        UpdateLayout();
        var button = _chords.Children.OfType<Grid>().Select(line => (Button)line.Children[0]).FirstOrDefault(change => (KeyChord)change.Tag == chord);
        (button ?? _add).Focus();
    }

    private void Say(string? message)
    {
        _message.Text = message ?? string.Empty;
        _message.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        _message.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        if (message is not null)
        {
            _message.UpdateLayout();
            _message.BringIntoView(); // In the last row it can open under the window's edge.
            Announce(message);
        }
    }

    /// <summary>Has screen readers say something that needn't stay on screen.</summary>
    private void Announce(string message) =>
        (UIElementAutomationPeer.FromElement(_add) ?? UIElementAutomationPeer.CreatePeerForElement(_add))?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.ImportantMostRecent,
            message,
            "DeskswapShortcut");

    private static Border KeyCap(string key)
    {
        var cap = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1, 1, 1, 2),
            MinWidth = 26,
            Padding = new Thickness(7, 2, 7, 3),
            Margin = new Thickness(0, 0, 4, 0),
            Child = new TextBlock { Text = key, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
        };
        ((TextBlock)cap.Child).SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        cap.SetResourceReference(Border.BackgroundProperty, "PageBackgroundBrush");
        cap.SetResourceReference(Border.BorderBrushProperty, "ControlStrongStrokeColorDefaultBrush");
        return cap;
    }

    private static Button IconButton(Geometry icon, string name)
    {
        var button = new Button { Content = Mark(icon, 14), Width = 32, Height = 32, Padding = default, Margin = new Thickness(6, 0, 0, 0), ToolTip = name };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static System.Windows.Shapes.Path Mark(Geometry icon, double size)
    {
        var mark = Icons.Draw(icon, size, Brushes.Black, 1.3);
        mark.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextFillColorPrimaryBrush");
        return mark;
    }
}

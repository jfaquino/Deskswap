using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Deskswap.Core;
using Deskswap.Ui.Overview;

namespace Deskswap.Ui.Settings;

/// <summary>
/// A desktop on the shelf of the Desktops page: its picture (click it to show the desktop, drag it to a monitor or to
/// another place), its number and name (click the name to change it), where it is, and a menu with everything else.
/// </summary>
internal sealed class DesktopCard : StackPanel
{
    private readonly SettingsText _text;
    private readonly Theme _theme;
    private readonly IDesktopActions _actions;
    private readonly Button _picture = new();
    private readonly Button _more = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _name = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0), MaxLength = 40, AllowDrop = false };
    private readonly TextBlock _where = new() { FontSize = 12, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Grid _row;
    private DesktopsState _state;
    private OverviewDesktop _desktop;
    private Point? _pressed;
    private double _drawnWidth;

    /// <summary>Initializes a new instance of the <see cref="DesktopCard"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="theme">The theme.</param>
    /// <param name="actions">What to do with desktops.</param>
    /// <param name="state">The state.</param>
    /// <param name="desktop">The desktop.</param>
    public DesktopCard(SettingsText text, Theme theme, IDesktopActions actions, DesktopsState state, OverviewDesktop desktop)
    {
        _text = text;
        _theme = theme;
        _actions = actions;
        _state = state;
        _desktop = desktop;
        Margin = new Thickness(0, 0, 0, 14);
        AllowDrop = true;
        _picture.SetResourceReference(StyleProperty, "BareButton");
        _more.SetResourceReference(StyleProperty, "BareButton");
        _name.SetResourceReference(StyleProperty, "NameBox");
        _where.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var dots = Icons.Draw(Icons.More, 16, Brushes.Black, 2);
        dots.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextFillColorSecondaryBrush");
        _more.Content = new Border { Width = 28, Height = 28, Background = Brushes.Transparent, Child = dots };
        Grid.SetColumn(_name, 1);
        Grid.SetColumn(_more, 2);
        _row = new Grid
        {
            Margin = new Thickness(0, 6, 0, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto },
            },
            Children = { new Border(), _name, _more },
        };
        Children.Add(_picture);
        Children.Add(_row);
        Children.Add(_where);

        _picture.Click += (_, _) => Picked?.Invoke(this, _desktop.Id);
        _picture.PreviewMouseLeftButtonDown += (_, e) => _pressed = e.GetPosition(this);
        _picture.PreviewMouseMove += (_, e) => DragIfMoved(e);
        _more.Click += (_, _) => OpenMenu();
        ContextMenuOpening += (_, e) =>
        {
            if (!_name.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                OpenMenu();
            }
        };
        _name.LostKeyboardFocus += (_, _) => CommitName();
        _name.GotKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(_name.SelectAll);
        _name.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                e.Handled = true; // Esc here leaves the name as it was; it doesn't close the window.
                if (e.Key == Key.Escape)
                {
                    _name.Text = _desktop.Title;
                }

                _picture.Focus();
            }
        };
        DragOver += (_, e) =>
        {
            bool fits = Dragged(e) is { } dragged && dragged != _desktop.Id;
            e.Effects = fits ? DragDropEffects.Move : DragDropEffects.None;
            Opacity = fits ? 0.6 : 1;
            e.Handled = true;
        };
        DragLeave += (_, _) => Opacity = 1;
        Drop += (_, e) =>
        {
            Opacity = 1;
            e.Handled = true;
            if (Dragged(e) is { } dragged && dragged != _desktop.Id)
            {
                _actions.Move(dragged, _desktop.Number);
            }
        };
        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _drawnWidth) > 1)
            {
                DrawPicture();
            }
        };
        Draw();
    }

    /// <summary>Raised when the user picked the desktop, to show it on the chosen monitor.</summary>
    public event EventHandler<DesktopId>? Picked;

    /// <summary>Reads the desktop being dragged, if that is what it is.</summary>
    /// <param name="e">The drag.</param>
    /// <returns>The desktop, or <see langword="null"/>.</returns>
    public static DesktopId? Dragged(DragEventArgs e) => e.Data.GetData(typeof(DesktopCard)) is DesktopCard card ? card._desktop.Id : null;

    /// <summary>Shows a new state of the desktop.</summary>
    /// <param name="state">The state.</param>
    /// <param name="desktop">The desktop.</param>
    public void Update(DesktopsState state, OverviewDesktop desktop)
    {
        bool same = DesktopsState.LooksLike(_desktop, desktop) && _state.Monitors.SequenceEqual(state.Monitors) && _state.IsPaused == state.IsPaused;
        _state = state;
        _desktop = desktop;
        if (!same)
        {
            Draw();
            DrawPicture();
        }
    }

    /// <summary>Gives the picture the keyboard.</summary>
    public void FocusPicture() => _picture.Focus();

    private void Draw()
    {
        _row.Children.RemoveAt(0);
        _row.Children.Insert(0, DesktopPicture.Chip(_desktop.Number));
        if (!_name.IsKeyboardFocusWithin)
        {
            _name.Text = _desktop.Title;
        }

        _name.ToolTip = _desktop.Title; // It may be cut.
        var monitor = _state.Monitors.FirstOrDefault(m => m.Id == _desktop.ShownOn);
        _where.Text = monitor is not null ? _text.ShownOn(monitor.Label) : _text.CountWindows(_desktop.Windows.Count);
        AutomationProperties.SetName(_picture, _text.ShowDesktop(_desktop.Title));
        AutomationProperties.SetHelpText(_picture, _where.Text);
        AutomationProperties.SetName(_name, _text.NameOf(_desktop.Number));
        AutomationProperties.SetName(_more, _text.MoreFor(_desktop.Title));
        _picture.IsEnabled = _name.IsEnabled = _more.IsEnabled = !_state.IsPaused;
    }

    private void DrawPicture()
    {
        if (ActualWidth < 1)
        {
            return; // Not laid out yet; its first size draws it.
        }

        _drawnWidth = ActualWidth;
        var monitor = _state.Monitors.FirstOrDefault(m => m.Id == _desktop.PreviewMonitor) ?? _state.Monitors[0];

        // Every card has the same height, so names line up; a portrait monitor's desktop is narrower.
        double height = Math.Round(ActualWidth * 9 / 16);
        double width = Math.Min(ActualWidth, height * monitor.Bounds.Width / Math.Max(1, monitor.Bounds.Height));
        _picture.Content = new Border
        {
            Width = ActualWidth,
            Height = height,
            Background = Brushes.Transparent,
            Child = DesktopPicture.Framed(_desktop, monitor, _theme, width, height, withName: false),
        };
    }

    private void DragIfMoved(MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed is not { } start)
        {
            _pressed = null;
            return;
        }

        var way = e.GetPosition(this) - start;
        if (Math.Abs(way.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(way.Y) >= SystemParameters.MinimumVerticalDragDistance)
        {
            _pressed = null;
            _picture.ReleaseMouseCapture();
            _ = DragDrop.DoDragDrop(_picture, new DataObject(typeof(DesktopCard), this), DragDropEffects.Move);
        }
    }

    private void CommitName()
    {
        string typed = _name.Text.Trim();
        if (typed != _desktop.Title)
        {
            _actions.Rename(_desktop.Id, typed.Length == 0 || typed == _text.DesktopNumber(_desktop.Number) ? null : typed);
        }

        _name.Text = typed.Length == 0 ? _text.DesktopNumber(_desktop.Number) : typed;
    }

    /// <summary>Everything that can be done to the desktop, for the keyboard and for whoever doesn't drag.</summary>
    private void OpenMenu()
    {
        Action? chosen = null;
        var menu = new ContextMenu { PlacementTarget = _more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var monitor in _state.Monitors.Where(m => m.Id != _desktop.ShownOn))
        {
            Add(_text.ShowOn(monitor.Label), () => _actions.Show(monitor.Id, _desktop.Id));
        }

        Add(_text.Rename, () => _name.Focus());
        menu.Items.Add(new Separator());
        Add(_text.MoveEarlier, () => _actions.Move(_desktop.Id, _desktop.Number - 1), _desktop.Number > 1);
        Add(_text.MoveLater, () => _actions.Move(_desktop.Id, _desktop.Number + 1), _desktop.Number < _state.Desktops.Count);
        menu.Items.Add(new Separator());
        Add(_text.Remove, () => _actions.Remove(_desktop.Id), _state.CanRemove);
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (chosen is not null)
            {
                _more.Focus(); // So the page knows which card had the keyboard, even if the card goes away.
                chosen();
            }
        });
        _more.ContextMenu = menu; // Gives it the window's look.
        menu.IsOpen = true;

        void Add(string name, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = name, IsEnabled = enabled };
            item.Click += (_, _) => chosen = action;
            menu.Items.Add(item);
        }
    }
}

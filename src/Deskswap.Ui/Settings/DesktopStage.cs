using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Deskswap.Core;
using Deskswap.Ui.Overview;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The user's monitors as they stand on the desk, each with a picture of the desktop it shows. One is chosen: the next
/// desktop picked goes there. A desktop can also be dropped on a monitor. When two trade places, so do their pictures.
/// </summary>
internal sealed class DesktopStage : Canvas
{
    private const double Gap = 8;

    private readonly Dictionary<MonitorId, RadioButton> _screens = [];
    private readonly Theme _theme;
    private Dictionary<DesktopId, Point> _centers = [];
    private DesktopsState _state;
    private double _drawnWidth;

    /// <summary>Initializes a new instance of the <see cref="DesktopStage"/> class.</summary>
    /// <param name="theme">The theme.</param>
    /// <param name="state">What to show.</param>
    public DesktopStage(Theme theme, DesktopsState state)
    {
        _theme = theme;
        _state = state;
        Chosen = state.Monitors[0].Id;
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged && Math.Abs(e.NewSize.Width - _drawnWidth) > 1)
            {
                Draw(animate: false);
            }
        };
    }

    /// <summary>Raised when the user chose a monitor.</summary>
    public event EventHandler? ChosenChanged;

    /// <summary>Raised when the user dropped a desktop on a monitor.</summary>
    public event EventHandler<(MonitorId Monitor, DesktopId Desktop)>? Dropped;

    /// <summary>Gets the monitor the next desktop goes to.</summary>
    public MonitorId Chosen { get; private set; }

    /// <summary>Shows a new state.</summary>
    /// <param name="state">The state.</param>
    public void Update(DesktopsState state)
    {
        _state = state;
        if (!state.Monitors.Any(m => m.Id == Chosen))
        {
            Chosen = state.Monitors[0].Id;
        }

        Draw(animate: IsVisible && SystemParameters.ClientAreaAnimation);
    }

    private void Draw(bool animate)
    {
        if (ActualWidth < 1)
        {
            return; // Not laid out yet; its first size draws it.
        }

        _drawnWidth = ActualWidth;
        var ids = _state.Monitors.Select(m => m.Id).ToHashSet();
        foreach (var gone in _screens.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            Children.Remove(_screens[gone]);
            _screens.Remove(gone);
        }

        var places = ScreenMap.Fit([.. _state.Monitors.Select(m => m.Bounds)], ActualWidth, Math.Clamp(ActualWidth * 0.34, 150, 340));
        double left = (ActualWidth - places.Max(p => p.Left + p.Width)) / 2;
        var before = _centers;
        _centers = [];
        foreach (var (place, monitor) in places.Zip(_state.Monitors))
        {
            var desktop = _state.ShownOn(monitor);
            if (!_screens.TryGetValue(monitor.Id, out var screen))
            {
                screen = CreateScreen(monitor.Id);
            }

            // Half the gap off each side, so touching monitors stay apart.
            screen.Width = Math.Max(1, place.Width - Gap);
            screen.Height = Math.Max(1, place.Height - Gap);
            SetLeft(screen, left + place.Left + (Gap / 2));
            SetTop(screen, place.Top + (Gap / 2));
            var picture = DesktopPicture.Framed(desktop, monitor, _theme, screen.Width, screen.Height, withName: _state.Monitors.Count > 1 || screen.Width > 200);
            screen.Content = picture;
            screen.IsChecked = monitor.Id == Chosen;
            screen.BorderThickness = new Thickness(_state.Monitors.Count > 1 ? 2 : 0); // The ring; one monitor is no choice.
            AutomationProperties.SetName(screen, monitor.Label);
            AutomationProperties.SetHelpText(screen, desktop.Title);
            screen.ToolTip = monitor.Label;

            var center = new Point(left + place.Left + (place.Width / 2), place.Top + (place.Height / 2));
            _centers[desktop.Id] = center;
            if (animate)
            {
                Arrive(picture, before.TryGetValue(desktop.Id, out var from) ? from - center : null);
            }
        }

        Height = places.Max(p => p.Top + p.Height);
    }

    /// <summary>A picture that was on another monitor travels from there; one from the shelf grows in.</summary>
    private static void Arrive(FrameworkElement picture, Vector? travel)
    {
        if (travel is { Length: < 1 })
        {
            return; // Where it was.
        }

        if (travel is { } way)
        {
            var move = new TranslateTransform();
            picture.RenderTransform = move;
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(way.X, 0, TimeSpan.FromMilliseconds(350)) { EasingFunction = ease });
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(way.Y, 0, TimeSpan.FromMilliseconds(350)) { EasingFunction = ease });
            return;
        }

        var grow = new ScaleTransform();
        picture.RenderTransform = grow;
        picture.RenderTransformOrigin = new Point(0.5, 0.5);
        var out260 = new DoubleAnimation(0.85, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, out260);
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, out260);
        picture.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(200)));
    }

    private RadioButton CreateScreen(MonitorId id)
    {
        var screen = new RadioButton { AllowDrop = true, GroupName = "Monitors" };
        screen.SetResourceReference(StyleProperty, "MonitorChoice");
        screen.Checked += (_, _) =>
        {
            if (Chosen != id)
            {
                Chosen = id;
                ChosenChanged?.Invoke(this, EventArgs.Empty);
            }
        };
        screen.DragOver += (_, e) =>
        {
            e.Effects = DesktopCard.Dragged(e) is null ? DragDropEffects.None : DragDropEffects.Move;
            screen.Opacity = e.Effects == DragDropEffects.None ? 1 : 0.7;
            e.Handled = true;
        };
        screen.DragLeave += (_, _) => screen.Opacity = 1;
        screen.Drop += (_, e) =>
        {
            screen.Opacity = 1;
            e.Handled = true;
            if (DesktopCard.Dragged(e) is { } desktop)
            {
                Dropped?.Invoke(this, (id, desktop));
            }
        };
        _screens[id] = screen;
        Children.Add(screen);
        return screen;
    }
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.Ui.Indicator;

/// <summary>
/// The desktop indicator on one monitor (overview-ux.md §6, design §6.2): a translucent pill near the top center of
/// the monitor with the desktop's name and a row of dots, one per desktop. It fades in, stays about a second and
/// fades out; a new indicator restarts it at once. It never takes focus or the mouse and stays above other windows.
/// One instance is reused per monitor.
/// </summary>
internal sealed class IndicatorPill : Window
{
    /// <summary>Distance from the top of the monitor's work area to the pill, in DIPs.</summary>
    private const double TopGap = 40;

    /// <summary>Transparent room around the pill for its shadow, in DIPs.</summary>
    private const double ShadowRoom = 24;

    private const double DotSize = 8;
    private const double NoticeCornerRadius = 8;

    /// <summary>How far the pill drops in as it appears, in DIPs.</summary>
    private const double EntranceDrop = 6;

    private static readonly TimeSpan FadeInDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan FadeOutDuration = TimeSpan.FromMilliseconds(250);

    private readonly nint _hwnd;
    private readonly Border _pill;
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly StackPanel _dots;
    private readonly StackPanel _lines;
    private readonly TranslateTransform _offset = new();
    private readonly DispatcherTimer _hold;
    private DisplayMonitor? _monitor;
    private bool _isNotice;
    private bool _fadingOut;

    /// <summary>Counts fades, so a fade that was replaced by a newer one never hides the pill when it ends.</summary>
    private int _fade;

    public IndicatorPill()
    {
        Title = "Deskswap indicator";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true; // Per-pixel alpha: rounded translucent pill with a soft shadow.
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;

        _title = new TextBlock
        {
            FontFamily = Theme.TextFont,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        _subtitle = new TextBlock
        {
            FontFamily = Theme.TextFont,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        };
        _dots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 2),
        };
        _lines = new StackPanel { Children = { _title, _subtitle, _dots } };
        _pill = new Border
        {
            Margin = new Thickness(ShadowRoom),
            RenderTransform = _offset,
            Child = _lines,
        };
        Content = _pill;

        _hold = new DispatcherTimer(DispatcherPriority.Normal);
        _hold.Tick += (_, _) => FadeOut();

        // Moving to a monitor with another scale: WPF resizes the window by the ratio of the two scales; size it
        // for its content again.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, Place);

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        WindowStyling.MakeClickThrough(_hwnd);
    }

    /// <summary>Gets the window handle.</summary>
    public nint Handle => _hwnd;

    /// <summary>Shows content on a monitor, or replaces what is shown right away and restarts the timer.</summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="content">What to show.</param>
    /// <param name="theme">The current theme.</param>
    public void Present(DisplayMonitor monitor, IndicatorContent content, Theme theme)
    {
        _monitor = monitor;
        _hold.Stop();
        Apply(content, theme);

        bool wasVisible = IsVisible;
        _fadingOut = false;
        if (!wasVisible)
        {
            StopAnimations();
            _pill.Opacity = 0;
            Place(); // Onto its monitor while hidden, so it appears there at that monitor's scale.
            Show();
        }

        Place();

        // Hook for the slide animation (issue #4): it will start here, together with the pill.
        FadeIn(entrance: !wasVisible);
        _hold.Interval = content.Duration;
        _hold.Start();
        Announce();
    }

    /// <summary>Hides the pill now, without fading.</summary>
    public void HideNow()
    {
        _hold.Stop();
        _fade++;
        _fadingOut = false;
        StopAnimations();
        Hide();
    }

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        _hold.Stop();
        base.OnClosed(e);
    }

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    private void Apply(IndicatorContent content, Theme theme)
    {
        _isNotice = content.IsNotice;
        var alignment = content.IsNotice ? TextAlignment.Left : TextAlignment.Center;

        _title.Text = content.Title;
        _title.FontSize = content.IsNotice ? 16 : 20;
        _title.Foreground = theme.Text;
        _title.TextAlignment = alignment;

        _subtitle.Text = content.Subtitle ?? string.Empty;
        _subtitle.Visibility = string.IsNullOrEmpty(content.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
        _subtitle.Foreground = theme.TextSecondary;
        _subtitle.TextAlignment = alignment;

        _pill.MinWidth = content.IsNotice ? 320 : 200;
        _pill.MaxWidth = content.IsNotice ? 520 : 560;
        _pill.Padding = content.IsNotice ? new Thickness(24, 16, 24, 18) : new Thickness(28, 12, 28, 12);
        _pill.Background = Surface(theme);
        _pill.BorderBrush = theme.Stroke;
        _pill.BorderThickness = new Thickness(theme.IsHighContrast ? 2 : 1);
        _pill.Effect = theme.IsHighContrast
            ? null
            : new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Color = Colors.Black, Opacity = theme.IsDark ? 0.45 : 0.22 };

        ApplyDots(content.Dots, theme);
        AutomationProperties.SetName(this, content.Subtitle is null ? content.Title : $"{content.Title}. {content.Subtitle}");
    }

    /// <summary>
    /// The pill's fill: the theme's base color, slightly translucent, like Acrylic over whatever is behind it.
    /// High contrast uses the opaque system color instead.
    /// </summary>
    private static SolidColorBrush Surface(Theme theme)
    {
        if (theme.IsHighContrast)
        {
            return theme.Backdrop;
        }

        var color = theme.Backdrop.Color;
        var brush = new SolidColorBrush(Color.FromArgb(theme.IsDark ? (byte)0xE0 : (byte)0xE8, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>Shows one dot per desktop, reusing the dots already there (at most <see cref="DesktopPool.MaxDesktops"/>).</summary>
    private void ApplyDots(IReadOnlyList<DesktopDot> dots, Theme theme)
    {
        int count = Math.Min(dots.Count, DesktopPool.MaxDesktops);
        while (_dots.Children.Count > count)
        {
            _dots.Children.RemoveAt(_dots.Children.Count - 1);
        }

        while (_dots.Children.Count < count)
        {
            _dots.Children.Add(new Ellipse { Width = DotSize, Height = DotSize, Margin = new Thickness(4, 0, 4, 0) });
        }

        for (int i = 0; i < count; i++)
        {
            var dot = (Ellipse)_dots.Children[i];
            switch (dots[i])
            {
                case DesktopDot.ShownHere:
                    dot.Fill = theme.AccentBrush;
                    dot.Stroke = null;
                    dot.Opacity = 1;
                    break;
                case DesktopDot.ShownElsewhere:
                    dot.Fill = Brushes.Transparent;
                    dot.Stroke = theme.IsHighContrast ? theme.Text : theme.TextSecondary;
                    dot.StrokeThickness = 1.5;
                    dot.Opacity = 1;
                    break;
                default:
                    dot.Fill = theme.TextSecondary;
                    dot.Stroke = null;
                    dot.Opacity = theme.IsHighContrast ? 1 : 0.35;
                    break;
            }
        }

        _dots.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Sizes the window to its content at its monitor's scale and puts it near the top center, topmost.</summary>
    private void Place()
    {
        if (_monitor is not { } monitor)
        {
            return;
        }

        // A change inside only marks that element for layout, not its parents: measure the whole pill again.
        _lines.InvalidateMeasure();
        _pill.InvalidateMeasure();
        _pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _pill.DesiredSize; // Includes the shadow room.
        double pillHeight = size.Height - (2 * ShadowRoom);
        _pill.CornerRadius = new CornerRadius(_isNotice ? NoticeCornerRadius : pillHeight / 2);

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)Math.Ceiling(size.Width * scale);
        int height = (int)Math.Ceiling(size.Height * scale);
        var work = monitor.WorkArea;
        int left = work.Left + ((work.Width - width) / 2);
        int top = work.Top + (int)Math.Round((TopGap - ShadowRoom) * scale);
        WindowStyling.PlaceTopmost(_hwnd, ScreenRect.FromSize(left, top, width, height));
    }

    private void FadeIn(bool entrance)
    {
        _fade++;
        if (!Animate)
        {
            StopAnimations();
            _pill.Opacity = 1;
            return;
        }

        // From wherever it is: a new indicator during a fade-out comes straight back.
        double from = _pill.Opacity;
        var duration = TimeSpan.FromMilliseconds(FadeInDuration.TotalMilliseconds * (1 - from));
        _pill.BeginAnimation(OpacityProperty, new DoubleAnimation(from, 1, duration));
        if (entrance)
        {
            _offset.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(-EntranceDrop, 0, FadeInDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private void FadeOut()
    {
        _hold.Stop();
        if (!Animate)
        {
            HideNow();
            return;
        }

        int fade = ++_fade;
        _fadingOut = true;
        var animation = new DoubleAnimation(_pill.Opacity, 0, FadeOutDuration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        animation.Completed += (_, _) =>
        {
            if (fade == _fade && _fadingOut)
            {
                HideNow();
            }
        };
        _pill.BeginAnimation(OpacityProperty, animation);
    }

    private void StopAnimations()
    {
        _pill.BeginAnimation(OpacityProperty, null);
        _offset.BeginAnimation(TranslateTransform.YProperty, null);
        _offset.Y = 0;
    }

    /// <summary>Lets screen readers announce the new text; the pill never takes focus, so nothing else would.</summary>
    private void Announce()
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(_title)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}

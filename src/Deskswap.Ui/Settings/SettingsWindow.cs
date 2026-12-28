using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Deskswap.Core;
using Deskswap.Platform;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The settings window: pages on the left, the chosen one on the right, as in Windows 11's Settings. Every change
/// applies and saves at once. <c>Esc</c> closes it.
/// </summary>
internal sealed class SettingsWindow : Window
{
    /// <summary>The size it opens with, in DIPs, if the monitor has room.</summary>
    private static readonly Size Preferred = new(1080, 780);

    /// <summary>The width, in DIPs, under which the list of pages shows only its icons.</summary>
    private const double NarrowWidth = 760;

    private readonly ContentControl _page = new() { Focusable = false };
    private readonly ScrollViewer _scroll;
    private readonly ListBox _pages;
    private readonly nint _hwnd;
    private readonly DispatcherTimer _inFront = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private Theme _theme;
    private bool _refreshing;
    private bool _offeringStartup;

    /// <summary>Initializes a new instance of the <see cref="SettingsWindow"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="current">Reads the current settings.</param>
    /// <param name="update">Applies and saves changed settings.</param>
    /// <param name="desktops">What the Desktops page shows and does.</param>
    /// <param name="startup">Turns starting with Windows on and off.</param>
    /// <param name="keys">Records shortcuts.</param>
    /// <param name="openTaskbarSettings">Opens Windows' taskbar settings.</param>
    /// <param name="notice">What went wrong with the settings file, if anything.</param>
    /// <param name="theme">The theme to open with.</param>
    public SettingsWindow(
        SettingsText text,
        Func<DeskswapSettings> current,
        Action<DeskswapSettings> update,
        IDesktopActions desktops,
        IStartWithWindows startup,
        IShortcutKeys keys,
        Action openTaskbarSettings,
        string? notice,
        Theme theme)
    {
        // One thing at a time: with a problem to tell, the offer waits for another opening.
        _offeringStartup = notice is null && startup.TakeOffer();
        _theme = theme;
        SettingsTheme.Apply(this, theme);
        Title = text.Title;
        FontFamily = Theme.TextFont;
        FontSize = 14;
        MinWidth = 560;
        MinHeight = 360;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        _pages = new ListBox { Margin = new Thickness(8, 0, 8, 8) };
        _pages.SetResourceReference(StyleProperty, "SettingsNavigation");
        AutomationProperties.SetName(_pages, text.Pages);
        AddPage(text.Desktops, Icons.Desktops, () => new DesktopsPage(text, _theme, desktops, notice, _offeringStartup ? AnswerOffer : null));
        AddPage(text.General, Icons.Settings, () => new GeneralPage(text, current, update, desktops, startup, () => _pages.SelectedIndex = 0, openTaskbarSettings, notice));
        AddPage(text.Shortcuts, Icons.Keyboard, () => new ShortcutsPage(text, current, update, keys));
        AddPage(text.About, Icons.Info, () => SettingsPage.About(text));
        _pages.SelectionChanged += (_, _) => ShowPage();

        _scroll = new ScrollViewer
        {
            Content = _page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        var name = new TextBlock
        {
            Text = ProductInfo.Name,
            FontFamily = SettingsTheme.DisplayFont,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 16, 8, 20), Children = { Logo.Draw(28), name } };
        var side = new StackPanel { Children = { brand, _pages } };
        var page = new Border { CornerRadius = new CornerRadius(10, 0, 0, 0), Child = _scroll };
        page.SetResourceReference(Border.BackgroundProperty, "PageBackgroundBrush");
        Grid.SetColumn(page, 1);
        double textScale = Theme.TextScale();
        var sideColumn = new ColumnDefinition { Width = new GridLength(220) };
        var layout = new Grid
        {
            ColumnDefinitions = { sideColumn, new ColumnDefinition() },
            Children = { side, page },
            LayoutTransform = new ScaleTransform(textScale, textScale),
        };
        layout.SizeChanged += (_, e) =>
        {
            // In a narrow window the page needs the room: the list keeps only its icons, as Windows 11's settings do.
            bool narrow = e.NewSize.Width < NarrowWidth;
            sideColumn.Width = new GridLength(narrow ? 64 : 220);
            brand.Margin = new Thickness(narrow ? 18 : 22, 16, narrow ? 0 : 8, 20);
            name.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            foreach (ListBoxItem item in _pages.Items)
            {
                ((StackPanel)item.Content).Children[1].Visibility = name.Visibility;
                item.ToolTip = narrow ? AutomationProperties.GetName(item) : null;
            }
        };
        Content = layout;
        _pages.SelectedIndex = 0;

        // Not in PreviewKeyDown: an open list takes Esc for itself first.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
        Activated += (_, _) => (_page.Content as GeneralPage)?.RefreshStartup(); // Back from Windows' Startup apps page, perhaps.
        _inFront.Tick += (_, _) =>
        {
            _inFront.Stop();
            Topmost = false; // Above every ordinary window, as the one in use.
        };
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) =>
        {
            _inFront.Stop();
            keys.StopRecording();
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        };

        // Turned on, the General page shows that it is, or what keeps it off. The button pressed is gone, so the list of
        // pages gets the keyboard.
        async void AnswerOffer(bool turnOn)
        {
            _offeringStartup = false;
            if (turnOn)
            {
                await startup.SwitchAsync(true);
                _pages.SelectedIndex = 1;
            }

            FocusPages();
        }

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        TaskbarIdentity.Set(_hwnd, OverviewButton.SettingsAppId); // Or it would share the button of a pin that started Deskswap (design §6.5).
        Closing += (_, _) => TaskbarIdentity.Clear(_hwnd);
        ColorTitleBar();
        Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this); // The tray app runs WinForms' message loop.
    }

    /// <summary>Shows the window on the monitor under the mouse, with the keyboard on the list of pages.</summary>
    public void Open()
    {
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;

        // Onto that monitor while hidden first, so WPF takes its scale before the size is worked out.
        WindowStyling.Place(_hwnd, ScreenRect.FromSize(area.Left, area.Top, area.Width / 2, area.Height / 2));
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double textScale = Theme.TextScale();
        int width = Math.Min((int)(Preferred.Width * textScale * scale), area.Width);
        int height = Math.Min((int)(Preferred.Height * textScale * scale), area.Height);
        WindowStyling.Place(
            _hwnd,
            ScreenRect.FromSize(area.Left + ((area.Width - width) / 2), area.Top + ((area.Height - height) / 2), width, height));

        // Kept off screen until its first frame is drawn: until then a WPF window is plain white, a flash in the dark theme.
        WindowStyling.SetCloaked(_hwnd, true);
        ContentRendered += (_, _) => WindowStyling.SetCloaked(_hwnd, false);
        Show();
        BringToFront();
        FocusPages();
    }

    /// <summary>Restores the window if it was minimized and gives it the keyboard.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        WindowStyling.Activate(_hwnd);
        StayInFront();
    }

    /// <summary>
    /// Keeps the window above others that come to the top in the next moments, such as those a switch is about to show:
    /// Windows puts them on top one by one, over some tens of milliseconds, and the user is working here.
    /// </summary>
    public void StayInFront()
    {
        Topmost = true;
        _inFront.Stop();
        _inFront.Start();
    }

    /// <summary>Shows where the desktops are now, once the UI thread is idle.</summary>
    public void RefreshDesktops()
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _refreshing = false;
            (_page.Content as IShowsDesktops)?.RefreshDesktops();
        });
    }

    /// <summary>Changes the colors to a theme's, if they differ from the ones shown.</summary>
    /// <param name="theme">The theme.</param>
    internal void UseTheme(Theme theme)
    {
        // Sent for many settings; only this changes what is drawn. High contrast themes differ in their system colors.
        if (!theme.IsHighContrast && !_theme.IsHighContrast && theme.IsDark == _theme.IsDark)
        {
            return;
        }

        _theme = theme;
        SettingsTheme.Apply(this, theme);
        ColorTitleBar();
        if (_page.Content is DesktopsPage)
        {
            ShowPage(); // Its miniatures are drawn in the theme's colors.
        }
    }

    // Windows announces it before WPF has read the new system colors.
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => UseTheme(Theme.Current()));

    private void FocusPages() => (_pages.ItemContainerGenerator.ContainerFromIndex(_pages.SelectedIndex) as ListBoxItem)?.Focus();

    private void ColorTitleBar()
    {
        var color = SettingsTheme.Background(_theme);
        WindowStyling.SetTitleBar(_hwnd, _theme.IsDark, _theme.IsHighContrast ? null : (color.R, color.G, color.B));
    }

    private void AddPage(string name, Geometry icon, Func<UIElement> create)
    {
        var mark = Icons.Draw(icon, 18, Brushes.Black, 1.4);
        mark.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, SettingsTheme.DesktopBrush(_pages.Items.Count + 1));
        var item = new ListBoxItem
        {
            Tag = create,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { mark, new TextBlock { Text = name, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
            },
        };
        item.SetResourceReference(StyleProperty, "SettingsNavigationItem");
        AutomationProperties.SetName(item, name);
        _pages.Items.Add(item);
    }

    private void ShowPage()
    {
        if (_pages.SelectedItem is ListBoxItem { Tag: Func<UIElement> create })
        {
            _page.Content = create();
            _scroll.ScrollToTop();
        }
    }
}

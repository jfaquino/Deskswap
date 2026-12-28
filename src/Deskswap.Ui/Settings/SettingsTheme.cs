using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The settings window's resources: WPF's Fluent dictionary for the controls, merged into that window only (never into an
/// application, so the overview and the indicator keep their own look), with Deskswap's colors on top
/// (docs/design-language.md). High contrast uses the system's colors alone.
/// </summary>
internal static class SettingsTheme
{
    private const string Styles = "pack://application:,,,/Deskswap.Ui;component/Settings/SettingsStyles.xaml";

    private const string Fluent = "pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.";

    /// <summary>Gets the font of titles and large numbers.</summary>
    public static FontFamily DisplayFont { get; } = new("Segoe UI Variable Display, Segoe UI");

    /// <summary>Gets the resource key of a desktop's color.</summary>
    /// <param name="number">The desktop's 1-based number.</param>
    /// <returns>The key.</returns>
    public static string DesktopBrush(int number) => $"Desktop{((number - 1) % DesktopPalette.Count) + 1}Brush";

    /// <summary>Gets the resource key of the faint wash of a desktop's color, for the back of an icon in that color.</summary>
    /// <param name="number">The desktop's 1-based number.</param>
    /// <returns>The key.</returns>
    public static string DesktopWash(int number) => $"Desktop{((number - 1) % DesktopPalette.Count) + 1}WashBrush";

    /// <summary>Gets the window's background, which its title bar shares.</summary>
    /// <param name="theme">The theme; not high contrast.</param>
    /// <returns>The color.</returns>
    public static Color Background(Theme theme) => theme.IsDark ? Color.FromRgb(0x15, 0x14, 0x18) : Color.FromRgb(0xEF, 0xEC, 0xF3);

    /// <summary>Replaces a window's resources with those of a theme; what is on screen changes at once.</summary>
    /// <param name="window">The window.</param>
    /// <param name="theme">The theme.</param>
    public static void Apply(FrameworkElement window, Theme theme)
    {
        // Registers "pack:" addresses, which WPF only does for an Application object; the tray app has none.
        RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);

        string variant = theme.IsHighContrast ? "HC" : theme.IsDark ? "Dark" : "Light";
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"{Fluent}{variant}.xaml") });
        resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Styles) });
        resources.MergedDictionaries.Add(theme.IsHighContrast ? HighContrastColors(theme) : Colors(theme));
        window.Resources = resources;
    }

    private static ResourceDictionary Colors(Theme theme)
    {
        bool dark = theme.IsDark;
        var accent = Of(DesktopPalette.ColorOf(1, dark));
        var ink = dark ? Color.FromRgb(0x1B, 0x1A, 0x1F) : System.Windows.Media.Colors.White;
        var card = dark ? Color.FromRgb(0x24, 0x22, 0x29) : System.Windows.Media.Colors.White;
        var colors = Common(Brush(accent), Brush(accent, 0.88), Brush(ink));
        colors["ApplicationBackgroundBrush"] = Brush(Background(theme));
        colors["PageBackgroundBrush"] = Brush(dark ? Color.FromRgb(0x1B, 0x1A, 0x1F) : Color.FromRgb(0xF8, 0xF6, 0xFA));
        colors["HeroBackgroundBrush"] = Brush(card);
        colors["CardBackgroundFillColorDefaultBrush"] = Brush(card);
        colors["CardStrokeColorDefaultBrush"] = Brush(dark ? Color.FromRgb(0x2E, 0x2C, 0x34) : Color.FromRgb(0xE3, 0xDF, 0xE9));
        colors["TextFillColorPrimaryBrush"] = Brush(dark ? Color.FromRgb(0xF4, 0xF2, 0xF7) : Color.FromRgb(0x1D, 0x1B, 0x22));
        colors["TextFillColorSecondaryBrush"] = Brush(dark ? Color.FromRgb(0xB4, 0xAF, 0xC0) : Color.FromRgb(0x62, 0x5D, 0x6E));
        for (int number = 1; number <= DesktopPalette.Count; number++)
        {
            var color = Of(DesktopPalette.ColorOf(number, dark));
            colors[DesktopBrush(number)] = Brush(color);
            colors[DesktopWash(number)] = Brush(color, dark ? 0.16 : 0.12);
        }

        return colors;
    }

    private static ResourceDictionary HighContrastColors(Theme theme)
    {
        var colors = Common(theme.AccentBrush, theme.AccentBrush, theme.OnAccent);
        colors["ApplicationBackgroundBrush"] = theme.Backdrop;
        colors["PageBackgroundBrush"] = theme.Backdrop;
        colors["HeroBackgroundBrush"] = theme.Backdrop;
        for (int number = 1; number <= DesktopPalette.Count; number++)
        {
            colors[DesktopBrush(number)] = theme.AccentBrush;
            colors[DesktopWash(number)] = theme.Backdrop;
        }

        return colors;
    }

    private static ResourceDictionary Common(SolidColorBrush accent, SolidColorBrush accentHover, SolidColorBrush ink) => new()
    {
        ["AccentFillColorDefaultBrush"] = accent,
        ["AccentFillColorSecondaryBrush"] = accentHover,
        ["TextOnAccentFillColorPrimaryBrush"] = ink,
        ["DesktopInkBrush"] = ink,
        ["ComboBoxBorderBrushFocused"] = accent,
        ["ComboBoxItemPillFillBrush"] = accent,
    };

    private static Color Of(Rgb color) => Color.FromRgb(color.Red, color.Green, color.Blue);

    private static SolidColorBrush Brush(Color color, double opacity = 1)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Deskswap.Ui.Overview;

namespace Deskswap.Ui.Settings;

/// <summary>A desktop in miniature, framed in its color (docs/design-language.md).</summary>
internal static class DesktopPicture
{
    /// <summary>The narrowest picture with room for a name next to the number.</summary>
    private const double RoomForName = 96;

    /// <summary>Draws a desktop.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="monitor">The monitor whose shape and wallpaper it has.</param>
    /// <param name="theme">The theme.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="withName">Whether to put its number and name on it, or only its number if it is small.</param>
    /// <returns>The picture.</returns>
    public static FrameworkElement Framed(OverviewDesktop desktop, OverviewMonitor monitor, Theme theme, double width, double height, bool withName)
    {
        const double Line = 3;
        double inner = Math.Max(1, width - (2 * Line));
        double innerHeight = Math.Max(1, height - (2 * Line));
        var miniature = DesktopMiniature.Draw(desktop, monitor, theme, inner, innerHeight);
        miniature.Clip = new RectangleGeometry(new Rect(0, 0, inner, innerHeight), 5, 5);
        var content = new Grid { Children = { miniature } };
        if (withName)
        {
            content.Children.Add(Tag(desktop, inner));
        }

        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(Line), Child = content, Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
        frame.SetResourceReference(Border.BorderBrushProperty, SettingsTheme.DesktopBrush(desktop.Number));
        frame.SetResourceReference(Border.BackgroundProperty, SettingsTheme.DesktopBrush(desktop.Number));
        return frame;
    }

    /// <summary>Draws a desktop's number on a chip of its color.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The chip.</returns>
    public static Border Chip(int number)
    {
        var text = new TextBlock
        {
            Text = number.ToString(CultureInfo.CurrentCulture),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "DesktopInkBrush");
        var chip = new Border { MinWidth = 20, Height = 20, Padding = new Thickness(4, 0, 4, 0), CornerRadius = new CornerRadius(5), Child = text, VerticalAlignment = VerticalAlignment.Center };
        chip.SetResourceReference(Border.BackgroundProperty, SettingsTheme.DesktopBrush(number));
        return chip;
    }

    private static Border Tag(OverviewDesktop desktop, double width)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { Chip(desktop.Number) } };
        if (width >= RoomForName)
        {
            var name = new TextBlock
            {
                Text = desktop.Title,
                FontSize = 12,
                Margin = new Thickness(7, 0, 6, 0),
                MaxWidth = width - 60,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            row.Children.Add(name);
        }

        var tag = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = row,
        };
        tag.SetResourceReference(Border.BackgroundProperty, "PageBackgroundBrush");
        return tag;
    }
}

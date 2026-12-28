using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace Deskswap.Ui.Settings;

/// <summary>Deskswap's mark: four desktops in the first four desktop colors (docs/design-language.md).</summary>
internal static class Logo
{
    /// <summary>Draws the mark, 32 units wide and 25 tall.</summary>
    /// <param name="width">Its width, in DIPs.</param>
    /// <returns>The mark.</returns>
    public static Viewbox Draw(double width)
    {
        var tiles = new Canvas { Width = 32, Height = 25 };
        for (int i = 0; i < 4; i++)
        {
            var tile = new Rectangle { Width = 14.5, Height = 11, RadiusX = 3, RadiusY = 3 };
            tile.SetResourceReference(Shape.FillProperty, SettingsTheme.DesktopBrush(i + 1));
            Canvas.SetLeft(tile, i % 2 * 17.5);
            Canvas.SetTop(tile, i / 2 * 14);
            tiles.Children.Add(tile);
        }

        return new Viewbox { Child = tiles, Width = width, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    }
}

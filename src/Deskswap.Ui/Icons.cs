using System.Windows;
using System.Windows.Media;
using Shapes = System.Windows.Shapes;

namespace Deskswap.Ui;

/// <summary>
/// Small line icons drawn as vector shapes on a 16-unit grid, rather than characters of an icon font: they don't
/// depend on that font being installed (or on the source file keeping its private-use characters intact), stay crisp
/// at any size and scale, and take the color they are given.
/// </summary>
internal static class Icons
{
    /// <summary>Gets the close mark (×).</summary>
    public static Geometry Close { get; } = Create("M 4.5,4.5 L 11.5,11.5 M 11.5,4.5 L 4.5,11.5");

    /// <summary>Gets a chevron pointing left.</summary>
    public static Geometry ChevronLeft { get; } = Create("M 10,3.5 L 5.5,8 L 10,12.5");

    /// <summary>Gets a chevron pointing right.</summary>
    public static Geometry ChevronRight { get; } = Create("M 6,3.5 L 10.5,8 L 6,12.5");

    /// <summary>Gets a monitor: a rounded screen on a short stand.</summary>
    public static Geometry Monitor { get; } = Create(
        "M 3,2.5 H 13 A 1.5,1.5 0 0 1 14.5,4 V 9.5 A 1.5,1.5 0 0 1 13,11 H 3 A 1.5,1.5 0 0 1 1.5,9.5 V 4 A 1.5,1.5 0 0 1 3,2.5 Z M 8,11 V 13.5 M 5.5,13.5 H 10.5");

    /// <summary>Draws an icon.</summary>
    /// <param name="icon">One of this class's icons (16-unit grid).</param>
    /// <param name="size">The icon's width and height, in DIPs.</param>
    /// <param name="brush">The line color.</param>
    /// <param name="thickness">The line width, in DIPs (whatever the size).</param>
    /// <returns>The icon, centered in what holds it.</returns>
    public static Shapes.Path Draw(Geometry icon, double size, Brush brush, double thickness)
    {
        ArgumentNullException.ThrowIfNull(icon);

        // The geometry is scaled, not the shape, so lines keep the width asked for at any icon size.
        var data = icon.CloneCurrentValue();
        data.Transform = new ScaleTransform(size / 16, size / 16);
        data.Freeze();
        return new Shapes.Path
        {
            Data = data,
            Width = size,
            Height = size,
            Stroke = brush,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
    }

    private static Geometry Create(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}

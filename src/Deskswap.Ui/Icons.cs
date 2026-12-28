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

    /// <summary>Gets two sliders, for general settings.</summary>
    public static Geometry Settings { get; } = Create(
        "M 1.5,5 H 8 M 12,5 H 14.5 M 8,5 A 2,2 0 1 0 12,5 A 2,2 0 1 0 8,5 M 1.5,11 H 4 M 8,11 H 14.5 M 4,11 A 2,2 0 1 0 8,11 A 2,2 0 1 0 4,11");

    /// <summary>Gets a keyboard: a rounded box with a few keys and a space bar.</summary>
    public static Geometry Keyboard { get; } = Create(
        "M 2.5,3.5 H 13.5 A 1,1 0 0 1 14.5,4.5 V 11.5 A 1,1 0 0 1 13.5,12.5 H 2.5 A 1,1 0 0 1 1.5,11.5 V 4.5 A 1,1 0 0 1 2.5,3.5 Z M 4.5,6.5 H 4.6 M 7,6.5 H 7.1 M 9.5,6.5 H 9.6 M 12,6.5 H 12.1 M 5,9.7 H 11");

    /// <summary>Gets an "i" in a circle.</summary>
    public static Geometry Info { get; } = Create(
        "M 1.5,8 A 6.5,6.5 0 1 0 14.5,8 A 6.5,6.5 0 1 0 1.5,8 M 8,7.2 V 11.3 M 8,4.8 V 4.9");

    /// <summary>Gets a desktop sliding: an arrow through the edge of a screen.</summary>
    public static Geometry Slide { get; } = Create(
        "M 9.5,3 H 3 A 1.5,1.5 0 0 0 1.5,4.5 V 11.5 A 1.5,1.5 0 0 0 3,13 H 9.5 M 6,8 H 14.5 M 11.5,5 L 14.5,8 L 11.5,11");

    /// <summary>Gets a window with its title bar, going down.</summary>
    public static Geometry MinimizedWindow { get; } = Create(
        "M 3,1.5 H 13 A 1.5,1.5 0 0 1 14.5,3 V 9 A 1.5,1.5 0 0 1 13,10.5 H 3 A 1.5,1.5 0 0 1 1.5,9 V 3 A 1.5,1.5 0 0 1 3,1.5 Z M 1.5,4.5 H 14.5 M 5,14 H 11");

    /// <summary>Gets an arrow going back around, for windows coming back.</summary>
    public static Geometry Return { get; } = Create("M 2,3 V 6.5 H 5.5 M 2.3,6.5 A 6,6 0 1 1 2.2,9.6");

    /// <summary>Gets three dots, for a menu with more.</summary>
    public static Geometry More { get; } = Create("M 3.4,8 H 3.6 M 7.9,8 H 8.1 M 12.4,8 H 12.6");

    /// <summary>Gets two screens trading places.</summary>
    public static Geometry Desktops { get; } = Create(
        "M 2.5,3 H 6 A 1,1 0 0 1 7,4 V 12 A 1,1 0 0 1 6,13 H 2.5 A 1,1 0 0 1 1.5,12 V 4 A 1,1 0 0 1 2.5,3 Z M 10,3 H 13.5 A 1,1 0 0 1 14.5,4 V 12 A 1,1 0 0 1 13.5,13 H 10 A 1,1 0 0 1 9,12 V 4 A 1,1 0 0 1 10,3 Z");

    /// <summary>Gets a clock.</summary>
    public static Geometry Clock { get; } = Create("M 1.5,8 A 6.5,6.5 0 1 0 14.5,8 A 6.5,6.5 0 1 0 1.5,8 M 8,4.3 V 8.2 L 10.6,9.8");

    /// <summary>Gets a power mark, for starting with Windows.</summary>
    public static Geometry Power { get; } = Create("M 8,1.5 V 7.5 M 4.7,3.7 A 5.6,5.6 0 1 0 11.3,3.7");

    /// <summary>Gets a plus sign.</summary>
    public static Geometry Plus { get; } = Create("M 8,3 V 13 M 3,8 H 13");

    /// <summary>Gets a window going left, to another desktop.</summary>
    public static Geometry MoveLeft { get; } = Create(
        "M 7,3 H 13 A 1.5,1.5 0 0 1 14.5,4.5 V 11.5 A 1.5,1.5 0 0 1 13,13 H 7 M 7,3 V 5 M 7,13 V 11 M 10.5,8 H 1.5 M 4.5,5 L 1.5,8 L 4.5,11");

    /// <summary>Gets a window going right, to another desktop.</summary>
    public static Geometry MoveRight { get; } = Create(
        "M 9,3 H 3 A 1.5,1.5 0 0 0 1.5,4.5 V 11.5 A 1.5,1.5 0 0 0 3,13 H 9 M 9,3 V 5 M 9,13 V 11 M 5.5,8 H 14.5 M 11.5,5 L 14.5,8 L 11.5,11");

    /// <summary>Gets a pin.</summary>
    public static Geometry Pin { get; } = Create("M 5,2 H 11 M 6,2 V 6.5 L 4,9.5 H 12 L 10,6.5 V 2 M 8,9.5 V 14");

    /// <summary>Gets a screen with a plus sign, for a new desktop.</summary>
    public static Geometry AddDesktop { get; } = Create(
        "M 3,2.5 H 13 A 1.5,1.5 0 0 1 14.5,4 V 12 A 1.5,1.5 0 0 1 13,13.5 H 3 A 1.5,1.5 0 0 1 1.5,12 V 4 A 1.5,1.5 0 0 1 3,2.5 Z M 8,5.5 V 10.5 M 5.5,8 H 10.5");

    /// <summary>Gets a screen with a minus sign, for removing a desktop.</summary>
    public static Geometry RemoveDesktop { get; } = Create(
        "M 3,2.5 H 13 A 1.5,1.5 0 0 1 14.5,4 V 12 A 1.5,1.5 0 0 1 13,13.5 H 3 A 1.5,1.5 0 0 1 1.5,12 V 4 A 1.5,1.5 0 0 1 3,2.5 Z M 5.5,8 H 10.5");

    /// <summary>Gets four tiles, for the overview.</summary>
    public static Geometry Overview { get; } = Create(
        "M 2,2.5 H 7 V 7 H 2 Z M 9,2.5 H 14 V 7 H 9 Z M 2,9 H 7 V 13.5 H 2 Z M 9,9 H 14 V 13.5 H 9 Z");

    /// <summary>Gets a window behind another, for every window of an app.</summary>
    public static Geometry AppWindows { get; } = Create(
        "M 5,5.5 H 13 A 1.5,1.5 0 0 1 14.5,7 V 12 A 1.5,1.5 0 0 1 13,13.5 H 5 A 1.5,1.5 0 0 1 3.5,12 V 7 A 1.5,1.5 0 0 1 5,5.5 Z M 1.5,10 V 4 A 1.5,1.5 0 0 1 3,2.5 H 11.5");

    /// <summary>Gets a pause mark in a circle.</summary>
    public static Geometry Pause { get; } = Create(
        "M 1.5,8 A 6.5,6.5 0 1 0 14.5,8 A 6.5,6.5 0 1 0 1.5,8 M 6.3,5.5 V 10.5 M 9.7,5.5 V 10.5");

    /// <summary>Gets a touchpad with its two buttons.</summary>
    public static Geometry Touchpad { get; } = Create(
        "M 3,2.5 H 13 A 1.5,1.5 0 0 1 14.5,4 V 12 A 1.5,1.5 0 0 1 13,13.5 H 3 A 1.5,1.5 0 0 1 1.5,12 V 4 A 1.5,1.5 0 0 1 3,2.5 Z M 1.5,10 H 14.5 M 8,10 V 13.5");

    /// <summary>Gets a screen with a taskbar and a button on it.</summary>
    public static Geometry Taskbar { get; } = Create(
        "M 3,2.5 H 13 A 1.5,1.5 0 0 1 14.5,4 V 12 A 1.5,1.5 0 0 1 13,13.5 H 3 A 1.5,1.5 0 0 1 1.5,12 V 4 A 1.5,1.5 0 0 1 3,2.5 Z M 1.5,9.5 H 14.5 M 7,11.5 H 9");

    /// <summary>Gets a closed lock.</summary>
    public static Geometry Lock { get; } = Create(
        "M 4,7 H 12 A 1,1 0 0 1 13,8 V 13 A 1,1 0 0 1 12,14 H 4 A 1,1 0 0 1 3,13 V 8 A 1,1 0 0 1 4,7 Z M 5,7 V 5 A 3,3 0 0 1 11,5 V 7");

    /// <summary>Gets a shield, for starting as administrator.</summary>
    public static Geometry Shield { get; } = Create(
        "M 8,1.5 L 13.5,3.5 V 7.5 C 13.5,11 11.2,13.3 8,14.5 C 4.8,13.3 2.5,11 2.5,7.5 V 3.5 Z");

    /// <summary>Gets a warning triangle.</summary>
    public static Geometry Warning { get; } = Create("M 8,2 L 14.5,13.5 H 1.5 Z M 8,6.2 V 9.6 M 8,11.5 V 11.6");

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

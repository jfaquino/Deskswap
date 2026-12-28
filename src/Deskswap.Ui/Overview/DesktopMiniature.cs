using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Deskswap.Ui.Overview;

/// <summary>A desktop in miniature: its monitor's wallpaper with its windows in their places, bottom-most first.</summary>
internal static class DesktopMiniature
{
    /// <summary>Draws a desktop.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="monitor">The monitor it is drawn on.</param>
    /// <param name="theme">The theme.</param>
    /// <param name="width">The width; windows are scaled by it.</param>
    /// <param name="height">The height.</param>
    /// <returns>The miniature.</returns>
    public static Canvas Draw(OverviewDesktop desktop, OverviewMonitor monitor, Theme theme, double width, double height)
    {
        var canvas = new Canvas { Width = width, Height = height, ClipToBounds = true };
        var wallpaper = Images.WallpaperView(monitor.Wallpaper, theme.Backdrop);
        wallpaper.Width = width;
        wallpaper.Height = height;
        canvas.Children.Add(wallpaper);

        double scale = width / Math.Max(1, monitor.Bounds.Width);
        foreach (var window in desktop.Windows)
        {
            var r = window.Bounds;
            double w = r.Width * scale;
            double h = r.Height * scale;
            if (w < 2 || h < 2)
            {
                continue;
            }

            var mini = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(2),
                BorderBrush = theme.Stroke,
                BorderThickness = new Thickness(0.5),
                Background = theme.Surface,
                ClipToBounds = true,
            };
            if (window.Image is { } image)
            {
                // Fill and crop (from the top left, where title bars are), never stretch: the window may have changed shape
                // since its picture was taken.
                var picture = new Image { Source = Images.ToBitmap(image), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                mini.Child = picture;
            }
            else if (Images.FromIcon(window.Icon) is { } icon)
            {
                double size = Math.Min(20, Math.Min(w, h) * 0.6);
                mini.Child = new Image { Source = icon, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }

            Canvas.SetLeft(mini, r.Left * scale);
            Canvas.SetTop(mini, r.Top * scale);
            canvas.Children.Add(mini);
        }

        return canvas;
    }
}

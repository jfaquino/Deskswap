namespace Deskswap.Core;

/// <summary>Lays out a small map of the monitors, as they are arranged on the desk.</summary>
public static class ScreenMap
{
    /// <summary>Scales monitors down to fit a space, keeping their arrangement and proportions.</summary>
    /// <param name="monitors">The monitors' bounds, in screen pixels.</param>
    /// <param name="maxWidth">The width of the space.</param>
    /// <param name="maxHeight">The height of the space.</param>
    /// <returns>Each monitor's place in the space, in the same order, with the top-left monitor edge at 0,0.</returns>
    public static IReadOnlyList<(double Left, double Top, double Width, double Height)> Fit(
        IReadOnlyList<ScreenRect> monitors, double maxWidth, double maxHeight)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (monitors.Count == 0)
        {
            return [];
        }

        int left = monitors.Min(m => m.Left);
        int top = monitors.Min(m => m.Top);
        double width = Math.Max(1, monitors.Max(m => m.Right) - left);
        double height = Math.Max(1, monitors.Max(m => m.Bottom) - top);
        double scale = Math.Min(maxWidth / width, maxHeight / height);
        return [.. monitors.Select(m => ((m.Left - left) * scale, (m.Top - top) * scale, m.Width * scale, m.Height * scale))];
    }
}

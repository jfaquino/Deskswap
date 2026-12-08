namespace Deskswap.Core;

/// <summary>Which way a monitor's content moves when it switches desktops (design §6.2).</summary>
public enum SlideDirection
{
    /// <summary>The content moves left: the monitor went to a higher desktop number (as on macOS).</summary>
    Left,

    /// <summary>The content moves right: the monitor went to a lower desktop number.</summary>
    Right,
}

/// <summary>A monitor whose content slides because it now shows another desktop.</summary>
/// <param name="Monitor">The monitor.</param>
/// <param name="Direction">Which way its content moves.</param>
public sealed record DesktopSlide(MonitorId Monitor, SlideDirection Direction);

/// <summary>
/// The slide animation when a monitor switches desktops outside the overview (design §6.2, overview-ux.md §7):
/// which monitors slide and which way, and how far along a slide is. Pure and deterministic.
/// </summary>
public static class DesktopSlides
{
    /// <summary>How long a slide takes, in milliseconds.</summary>
    public const double DurationMs = 200;

    /// <summary>How long the fade that replaces it takes when Windows "Animation effects" is off (half the slide).</summary>
    public const double FadeDurationMs = DurationMs / 2;

    /// <summary>
    /// Gets the monitors that switched desktops between two states of the pool, and which way each one's content
    /// slides. A monitor slides only if it shows another desktop afterwards; its content moves left when the new
    /// desktop's number is higher. Numbers are compared as they were before the change, so removing a desktop or
    /// adding one (it goes at the end) still slides the right way. Monitors connected or disconnected in between
    /// don't slide.
    /// </summary>
    /// <param name="before">The desktops before the change, as <see cref="DesktopPool.GetDesktops"/> returned them.</param>
    /// <param name="after">The desktops after the change.</param>
    /// <param name="enabled">Whether the slide animation is on (<see cref="DeskswapSettings.SlideAnimation"/>).</param>
    /// <returns>The slides, in monitor order of <paramref name="after"/>; empty when turned off.</returns>
    public static IReadOnlyList<DesktopSlide> Plan(IReadOnlyList<DesktopInfo> before, IReadOnlyList<DesktopInfo> after, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (!enabled)
        {
            return [];
        }

        var numberBefore = before.ToDictionary(d => d.Id, d => d.Number);
        var shownBefore = before.Where(d => d.ShownOn is not null).ToDictionary(d => d.ShownOn!.Value, d => d.Id);
        var slides = new List<DesktopSlide>();
        foreach (var desktop in after.Where(d => d.ShownOn is not null).OrderBy(d => d.Number))
        {
            var monitor = desktop.ShownOn!.Value;
            if (!shownBefore.TryGetValue(monitor, out var previous) || previous == desktop.Id)
            {
                continue;
            }

            int from = numberBefore[previous];
            int to = numberBefore.GetValueOrDefault(desktop.Id, int.MaxValue); // A new desktop goes at the end.
            slides.Add(new DesktopSlide(monitor, to > from ? SlideDirection.Left : SlideDirection.Right));
        }

        return slides;
    }

    /// <summary>
    /// Gets how far a slide has gone: it starts fast and eases out (cubic), like Deskswap's other motion, so the new
    /// desktop shows up at once and the slide settles softly.
    /// </summary>
    /// <param name="elapsedMs">Time since the slide's first frame.</param>
    /// <param name="durationMs">The slide's duration.</param>
    /// <returns>0 at the start, 1 when done; never outside that range.</returns>
    public static double Progress(double elapsedMs, double durationMs)
    {
        if (durationMs <= 0 || elapsedMs >= durationMs)
        {
            return 1;
        }

        double t = Math.Max(0, elapsedMs / durationMs);
        return 1 - Math.Pow(1 - t, 3);
    }
}

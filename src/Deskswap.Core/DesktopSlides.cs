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
/// <param name="SwapsWith">
/// The other monitor, when the two traded desktops (a swap, design §3.2): each desktop then travels across to the
/// other monitor instead of sliding, so it is clear the desktops changed places. <see langword="null"/> otherwise.
/// </param>
public sealed record DesktopSlide(MonitorId Monitor, SlideDirection Direction, MonitorId? SwapsWith = null);

/// <summary>
/// The slide animation when a monitor switches desktops outside the overview (design §6.2, overview-ux.md §7):
/// which monitors slide and which way, and how far along a slide is. Pure and deterministic.
/// </summary>
public static class DesktopSlides
{
    /// <summary>How long a slide takes, in milliseconds (as on macOS: long enough to see where the desktop went).</summary>
    public const double DurationMs = 350;

    /// <summary>How long the fade that replaces it takes when Windows "Animation effects" is off (half the slide).</summary>
    public const double FadeDurationMs = DurationMs / 2;

    /// <summary>
    /// Gets the monitors that switched desktops between two states of the pool, and which way each one's content
    /// slides. A monitor slides only if it shows another desktop afterwards; its content moves left when the new
    /// desktop's number is higher. Numbers are compared as they were before the change, so removing a desktop or
    /// adding one (it goes at the end) still slides the right way. Monitors connected or disconnected in between
    /// don't slide. Two monitors that traded desktops are marked as a swap (<see cref="DesktopSlide.SwapsWith"/>).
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
        var shownAfter = after.Where(d => d.ShownOn is not null).ToDictionary(d => d.Id, d => d.ShownOn!.Value);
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
            // A swap: this monitor's old desktop went to the monitor whose old desktop came here.
            MonitorId? swapsWith = shownAfter.TryGetValue(previous, out var other)
                && shownBefore.TryGetValue(other, out var otherPrevious) && otherPrevious == desktop.Id
                ? other
                : null;
            slides.Add(new DesktopSlide(monitor, to > from ? SlideDirection.Left : SlideDirection.Right, swapsWith));
        }

        return slides;
    }

    /// <summary>
    /// Gets how far a slide has gone: it gathers speed briefly, then glides into place (the "standard" curve,
    /// cubic-bezier(0.4, 0, 0.2, 1)), so the eye can follow both desktops moving instead of seeing a jump. A slide that
    /// carries on from one already moving (the shortcut pressed again, design §6.2) doesn't gather speed again: it
    /// starts at speed and only glides into place (the "decelerate" curve, cubic-bezier(0, 0, 0.2, 1)).
    /// </summary>
    /// <param name="elapsedMs">Time since the slide's first frame.</param>
    /// <param name="durationMs">The slide's duration.</param>
    /// <param name="alreadyMoving">Whether it carries on from a slide that was moving.</param>
    /// <returns>0 at the start, 1 when done; never outside that range.</returns>
    public static double Progress(double elapsedMs, double durationMs, bool alreadyMoving = false)
    {
        if (durationMs <= 0 || elapsedMs >= durationMs)
        {
            return 1;
        }

        return elapsedMs <= 0 ? 0 : CubicBezier(elapsedMs / durationMs, alreadyMoving ? 0 : 0.4, 0, 0.2, 1);
    }

    /// <summary>Evaluates a CSS-style cubic Bézier easing curve from (0, 0) to (1, 1) at time <paramref name="x"/>.</summary>
    private static double CubicBezier(double x, double x1, double y1, double x2, double y2)
    {
        // Find the curve parameter whose x is the time (x grows monotonically for these control points), then its y.
        double low = 0, high = 1, t = x;
        for (int i = 0; i < 30; i++)
        {
            double value = Bezier(t, x1, x2);
            if (Math.Abs(value - x) < 1e-7)
            {
                break;
            }

            if (value < x)
            {
                low = t;
            }
            else
            {
                high = t;
            }

            t = (low + high) / 2;
        }

        return Bezier(t, y1, y2);

        static double Bezier(double t, double p1, double p2)
        {
            double u = 1 - t;
            return (3 * u * u * t * p1) + (3 * u * t * t * p2) + (t * t * t);
        }
    }
}

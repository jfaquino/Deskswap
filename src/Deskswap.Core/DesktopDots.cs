namespace Deskswap.Core;

/// <summary>How one desktop appears in the indicator's row of dots (overview-ux.md §6).</summary>
public enum DesktopDot
{
    /// <summary>The desktop is hidden: a faint dot.</summary>
    Hidden,

    /// <summary>The desktop is shown on the monitor the indicator is on: a filled accent dot.</summary>
    ShownHere,

    /// <summary>The desktop is shown on another monitor: a ring.</summary>
    ShownElsewhere,
}

/// <summary>Computes the indicator's row of dots, one per desktop, from the pool's state.</summary>
public static class DesktopDots
{
    /// <summary>Gets one dot per desktop, in desktop order, as seen from a monitor.</summary>
    /// <param name="desktops">The pool's desktops, as <see cref="DesktopPool.GetDesktops"/> returns them.</param>
    /// <param name="monitor">The monitor the indicator is on.</param>
    /// <returns>
    /// The dots, ordered by desktop number; never more than <see cref="DesktopPool.MaxDesktops"/>.
    /// </returns>
    public static IReadOnlyList<DesktopDot> For(IReadOnlyList<DesktopInfo> desktops, MonitorId monitor)
    {
        ArgumentNullException.ThrowIfNull(desktops);
        return
        [
            .. desktops
                .OrderBy(d => d.Number)
                .Take(DesktopPool.MaxDesktops)
                .Select(d => d.ShownOn switch
                {
                    null => DesktopDot.Hidden,
                    { } shown when shown == monitor => DesktopDot.ShownHere,
                    _ => DesktopDot.ShownElsewhere,
                }),
        ];
    }
}

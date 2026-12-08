namespace Deskswap.Core;

/// <summary>How the expanded desktop strip's cards fit a monitor.</summary>
/// <param name="CardWidth">The width of each card.</param>
/// <param name="Gap">The space between cards.</param>
/// <param name="Overflows">Whether the row is wider than the space even at the smallest card size, so it scrolls.</param>
public readonly record struct StripFit(double CardWidth, double Gap, bool Overflows);

/// <summary>
/// Sizes and scrolls the overview's desktop strip (overview-ux.md §3.1). Cards shrink, with their gaps, to fit the
/// monitor's width down to a minimum size; only past that does the row scroll sideways. Names in the collapsed strip
/// are shortened, longest first, before that row scrolls. Units are whatever the caller uses (DIPs in the overview).
/// Pure and deterministic.
/// </summary>
/// <remarks>
/// Scroll offsets are measured in "row" coordinates: the row includes a margin on each side, so an offset of 0 shows
/// the first item clear of the left edge and the largest offset shows the last item clear of the right edge.
/// </remarks>
public static class StripLayout
{
    /// <summary>Sizes the cards of the expanded strip.</summary>
    /// <param name="count">How many cards (desktops, plus <c>+</c> when shown).</param>
    /// <param name="available">The width the cards may take, margins excluded.</param>
    /// <param name="preferredWidth">The card width to use when there is room.</param>
    /// <param name="minWidth">The smallest card width before the row scrolls instead of shrinking further.</param>
    /// <param name="gap">The space between cards at the preferred width.</param>
    /// <param name="minGap">The smallest space between cards; gaps shrink in proportion to the cards down to this.</param>
    /// <returns>The card width and gap to use, and whether the row is wider than <paramref name="available"/>.</returns>
    public static StripFit FitCards(int count, double available, double preferredWidth, double minWidth, double gap, double minGap)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(preferredWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(minWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(minGap);
        ArgumentOutOfRangeException.ThrowIfLessThan(gap, minGap);
        minWidth = Math.Min(minWidth, preferredWidth);
        if (count <= 1)
        {
            return new StripFit(preferredWidth, gap, count == 1 && preferredWidth > available);
        }

        int gaps = count - 1;
        double GapFor(double width) => Math.Clamp(gap * width / preferredWidth, minGap, gap);
        double RowFor(double width) => (count * width) + (gaps * GapFor(width));

        if (RowFor(preferredWidth) <= available)
        {
            return new StripFit(preferredWidth, gap, false);
        }

        // Gaps shrink with the cards (gap * w / preferred) until they reach their minimum, then stay there.
        double width = available / (count + (gaps * gap / preferredWidth));
        if (GapFor(width) <= minGap)
        {
            width = (available - (gaps * minGap)) / count;
        }

        if (width >= minWidth)
        {
            return new StripFit(width, GapFor(width), false);
        }

        return new StripFit(minWidth, GapFor(minWidth), RowFor(minWidth) > available);
    }

    /// <summary>
    /// Shortens the names of the collapsed strip to fit: the longest are cut first, down to a common width, and none
    /// below <paramref name="minWidth"/>.
    /// </summary>
    /// <param name="natural">Each name's full width.</param>
    /// <param name="available">The width the names may take, margins excluded.</param>
    /// <param name="gap">The space between names.</param>
    /// <param name="minWidth">The narrowest a name may be cut to (names already narrower keep their width).</param>
    /// <returns>Each name's width, in the same order.</returns>
    public static IReadOnlyList<double> FitPills(IReadOnlyList<double> natural, double available, double gap, double minWidth)
    {
        ArgumentNullException.ThrowIfNull(natural);
        ArgumentOutOfRangeException.ThrowIfNegative(gap);
        ArgumentOutOfRangeException.ThrowIfNegative(minWidth);
        if (natural.Count == 0)
        {
            return [];
        }

        double room = available - (gap * (natural.Count - 1));
        if (natural.Sum() <= room)
        {
            return [.. natural];
        }

        // Find the cap c with sum(min(w, c)) == room: walk the widths from narrowest, giving each its full width while
        // the rest can share what is left at least as wide as it.
        var sorted = natural.OrderBy(w => w).ToArray();
        double cap = minWidth;
        double used = 0;
        for (int i = 0; i < sorted.Length; i++)
        {
            double share = (room - used) / (sorted.Length - i);
            if (share <= sorted[i])
            {
                cap = share;
                break;
            }

            used += sorted[i];
        }

        cap = Math.Max(cap, minWidth);
        return [.. natural.Select(w => Math.Min(w, cap))];
    }

    /// <summary>Gets the width of the scrolling row: the items and gaps plus a margin on each side.</summary>
    /// <param name="itemsWidth">The width of the items and the gaps between them.</param>
    /// <param name="margin">The margin on each side.</param>
    /// <returns>The row's width.</returns>
    public static double RowWidth(double itemsWidth, double margin) => itemsWidth + (2 * margin);

    /// <summary>Gets the largest scroll offset.</summary>
    /// <param name="rowWidth">The row's width, margins included.</param>
    /// <param name="viewport">The visible width.</param>
    /// <returns>The largest offset; 0 when the row fits.</returns>
    public static double MaxScroll(double rowWidth, double viewport) => Math.Max(0, rowWidth - viewport);

    /// <summary>Clamps a scroll offset to the row.</summary>
    /// <param name="offset">The offset.</param>
    /// <param name="rowWidth">The row's width, margins included.</param>
    /// <param name="viewport">The visible width.</param>
    /// <returns>The offset, between 0 and <see cref="MaxScroll"/>.</returns>
    public static double ClampScroll(double offset, double rowWidth, double viewport) =>
        Math.Clamp(offset, 0, MaxScroll(rowWidth, viewport));

    /// <summary>Scrolls as little as needed to show an item fully, clear of the edges.</summary>
    /// <param name="offset">The current offset.</param>
    /// <param name="left">The item's left edge, in row coordinates.</param>
    /// <param name="width">The item's width.</param>
    /// <param name="viewport">The visible width.</param>
    /// <param name="rowWidth">The row's width, margins included.</param>
    /// <param name="inset">How far from each edge the item must be (room for the edge fade and arrows).</param>
    /// <returns>The new offset (the current one if the item is already in view).</returns>
    public static double ScrollToShow(double offset, double left, double width, double viewport, double rowWidth, double inset)
    {
        if (left - inset < offset)
        {
            offset = left - inset;
        }
        else if (left + width + inset > offset + viewport)
        {
            offset = left + width + inset - viewport;
        }

        return ClampScroll(offset, rowWidth, viewport);
    }

    /// <summary>Scrolls so an item is centered, as far as the row allows.</summary>
    /// <param name="left">The item's left edge, in row coordinates.</param>
    /// <param name="width">The item's width.</param>
    /// <param name="viewport">The visible width.</param>
    /// <param name="rowWidth">The row's width, margins included.</param>
    /// <returns>The offset.</returns>
    public static double ScrollToCenter(double left, double width, double viewport, double rowWidth) =>
        ClampScroll(left + (width / 2) - (viewport / 2), rowWidth, viewport);

    /// <summary>
    /// The speed to scroll at while something is dragged near an edge: zero outside the edge zones, growing to
    /// <paramref name="maxSpeed"/> at the edge itself. Negative scrolls toward the start.
    /// </summary>
    /// <param name="x">The pointer's position in the visible area.</param>
    /// <param name="viewport">The visible width.</param>
    /// <param name="zone">How wide each edge zone is.</param>
    /// <param name="maxSpeed">The speed at the very edge (units per second).</param>
    /// <returns>The scroll speed.</returns>
    public static double EdgeScrollSpeed(double x, double viewport, double zone, double maxSpeed)
    {
        if (zone <= 0 || viewport <= 2 * zone)
        {
            return 0;
        }

        if (x < zone)
        {
            return -maxSpeed * Ease(Math.Clamp((zone - x) / zone, 0, 1));
        }

        if (x > viewport - zone)
        {
            return maxSpeed * Ease(Math.Clamp((x - (viewport - zone)) / zone, 0, 1));
        }

        return 0;

        // Gentle at the start of the zone, so passing near an edge barely moves the row.
        static double Ease(double t) => 0.15 + (0.85 * t * t);
    }
}

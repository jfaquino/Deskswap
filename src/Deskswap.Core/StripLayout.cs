namespace Deskswap.Core;

/// <summary>How the expanded desktop strip's cards fit a monitor.</summary>
/// <param name="CardWidth">The width of each card.</param>
/// <param name="Gap">The space between cards.</param>
/// <param name="Overflows">Whether the row is wider than the space even at the smallest card size, so it scrolls.</param>
/// <param name="Magnification">
/// How much the card nearest the pointer grows (1 = not at all); the space it takes is already left free.
/// </param>
public readonly record struct StripFit(double CardWidth, double Gap, bool Overflows, double Magnification = 1);

/// <summary>Where one card of the strip goes along the row, and how wide it is.</summary>
/// <param name="Left">The card's left edge.</param>
/// <param name="Width">The card's width.</param>
public readonly record struct StripSlot(double Left, double Width)
{
    /// <summary>Gets the card's right edge.</summary>
    public double Right => Left + Width;
}

/// <summary>
/// Sizes and scrolls the overview's desktop strip (overview-ux.md §3.1). Cards shrink, with their gaps, to fit the
/// monitor's width down to a minimum size; only past that does the row scroll sideways. Names in the collapsed strip
/// are shortened, longest first, before that row scrolls. Units are whatever the caller uses (DIPs in the overview).
/// With many desktops, cards rest small and the ones nearest the pointer grow, as icons do in the macOS Dock with
/// magnification on (<see cref="FitMagnified"/>, <see cref="Magnify"/>). Pure and deterministic.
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
    /// The smallest magnification worth having: below it, cards stay still (a few percent of growth reads as jitter).
    /// </summary>
    public const double MinMagnification = 1.2;

    /// <summary>
    /// Sizes the cards of the expanded strip when the cards near the pointer grow (Dock-style). Cards keep their preferred
    /// size while they fit; otherwise they rest smaller and the one under the pointer grows back toward the preferred
    /// size (at most <paramref name="maxMagnification"/> times). The room the grown cards need is left free, so the row
    /// never runs past <paramref name="available"/> while magnified.
    /// </summary>
    /// <param name="count">How many cards.</param>
    /// <param name="available">The width the cards may take, margins excluded.</param>
    /// <param name="preferredWidth">The card width to use when there is room (and the most a card grows to).</param>
    /// <param name="minWidth">The smallest resting card width.</param>
    /// <param name="gap">The space between cards at the preferred width.</param>
    /// <param name="minGap">The smallest space between cards.</param>
    /// <param name="maxMagnification">The most the card under the pointer grows; 1 turns magnification off.</param>
    /// <param name="radius">How far magnification reaches on each side of the pointer, in cards.</param>
    /// <returns>The resting card width and gap, the magnification, and whether the row overflows anyway.</returns>
    public static StripFit FitMagnified(
        int count,
        double available,
        double preferredWidth,
        double minWidth,
        double gap,
        double minGap,
        double maxMagnification,
        double radius)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMagnification, 1);
        if (maxMagnification < MinMagnification || count <= 1)
        {
            return FitCards(count, available, preferredWidth, minWidth, gap, minGap);
        }

        var plain = FitCards(count, available, preferredWidth, preferredWidth / MinMagnification, gap, minGap);
        if (!plain.Overflows)
        {
            return plain; // Cards fit at (nearly) their preferred size: no need to magnify.
        }

        if (minWidth >= preferredWidth / MinMagnification)
        {
            return FitCards(count, available, preferredWidth, minWidth, gap, minGap); // Too little to grow into.
        }

        double GapFor(double width) => Math.Clamp(gap * width / preferredWidth, minGap, gap);
        double Row(double width) => (count * width) + ((count - 1) * GapFor(width));
        double MagnificationFor(double width) => Math.Min(maxMagnification, preferredWidth / width);
        double Total(double width) => Row(width) + MagnifiedGrowth(count, width, GapFor(width), MagnificationFor(width), radius);

        if (Total(minWidth) <= available)
        {
            // Largest resting width whose magnified row still fits. Below preferred / MinMagnification the total grows
            // with the width (each card adds more than the magnification takes back), so bisection is sound.
            double low = minWidth;
            double high = preferredWidth / MinMagnification;
            for (int i = 0; i < 48; i++)
            {
                double mid = (low + high) / 2;
                if (Total(mid) <= available)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            return new StripFit(low, GapFor(low), false, MagnificationFor(low));
        }

        // Even the smallest cards leave too little room for full magnification: magnify less, if that is still worth it.
        double growthPerUnit = MagnifiedGrowth(count, minWidth, GapFor(minWidth), 2, radius);
        double magnification = 1 + ((available - Row(minWidth)) / Math.Max(1e-9, growthPerUnit));
        if (magnification >= MinMagnification)
        {
            return new StripFit(minWidth, GapFor(minWidth), false, Math.Min(magnification, MagnificationFor(minWidth)));
        }

        return FitCards(count, available, preferredWidth, minWidth, gap, minGap);
    }

    /// <summary>
    /// The most one card size may shrink to the next in <see cref="FitStepped"/>: to 70 % of it. Bigger changes read as
    /// jumps even when animated, and leave cards much smaller than there is room for just past a step (at 55 %, 8 desktops
    /// at 1080p got 141 DIP cards with room for 206); smaller ones would make the size change more often.
    /// </summary>
    public const double MinStepRatio = 0.7;

    /// <summary>
    /// Sizes the cards in as few fixed steps as possible, so they don't change size with every desktop added or removed,
    /// nor jump straight from large to tiny. The steps run from the preferred size down to the size that fits
    /// <paramref name="maxCount"/> cards (see <see cref="FitMagnified"/>), evenly spaced by ratio, with as few in between
    /// as keep each step within <see cref="MinStepRatio"/> of the last (usually two). The cards take the largest step
    /// whose row (magnified, when cards magnify) fits.
    /// </summary>
    /// <param name="count">How many cards.</param>
    /// <param name="maxCount">The most cards there can be; the last step is the size that fits this many.</param>
    /// <param name="available">The width the cards may take, margins excluded.</param>
    /// <param name="preferredWidth">The card width to use when there is room (and the most a card grows to).</param>
    /// <param name="minWidth">The smallest resting card width.</param>
    /// <param name="gap">The space between cards at the preferred width.</param>
    /// <param name="minGap">The smallest space between cards.</param>
    /// <param name="maxMagnification">The most the card under the pointer grows; 1 turns magnification off.</param>
    /// <param name="radius">How far magnification reaches on each side of the pointer, in cards.</param>
    /// <returns>The resting card width and gap, the magnification, and whether this row overflows anyway.</returns>
    public static StripFit FitStepped(
        int count,
        int maxCount,
        double available,
        double preferredWidth,
        double minWidth,
        double gap,
        double minGap,
        double maxMagnification,
        double radius)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMagnification, 1);
        var last = FitMagnified(Math.Max(count, maxCount), available, preferredWidth, minWidth, gap, minGap, maxMagnification, radius);
        double span = last.CardWidth / preferredWidth;
        int steps = span >= 1 ? 0 : (int)Math.Ceiling((Math.Log(span) / Math.Log(MinStepRatio)) - 1e-9);
        double ratio = steps == 0 ? 1 : Math.Pow(span, 1.0 / steps);
        for (int i = 0; i < steps; i++)
        {
            double width = preferredWidth * Math.Pow(ratio, i);
            double magnification = Math.Min(maxMagnification, preferredWidth / width);
            var step = new StripFit(width, Math.Clamp(gap * width / preferredWidth, minGap, gap), false, magnification >= MinMagnification ? magnification : 1);
            if (count <= 1 || Fits(step))
            {
                return step;
            }
        }

        bool overflows = count > 1 && !Fits(last with { Overflows = false });
        return last with { Overflows = overflows, Magnification = overflows ? 1 : last.Magnification };

        bool Fits(StripFit fit)
        {
            double row = (count * fit.CardWidth) + ((count - 1) * fit.Gap);
            double growth = fit.Magnification > 1 ? MagnifiedGrowth(count, fit.CardWidth, fit.Gap, fit.Magnification, radius) : 0;
            return row + growth <= available + 0.5;
        }
    }

    /// <summary>The most a row of cards widens when magnified, wherever the pointer is.</summary>
    /// <param name="count">How many cards.</param>
    /// <param name="cardWidth">The resting card width.</param>
    /// <param name="gap">The space between cards.</param>
    /// <param name="magnification">How much the card under the pointer grows.</param>
    /// <param name="radius">How far magnification reaches on each side of the pointer, in cards.</param>
    /// <returns>The largest extra width.</returns>
    public static double MagnifiedGrowth(int count, double cardWidth, double gap, double magnification, double radius)
    {
        if (count <= 0 || magnification <= 1)
        {
            return 0;
        }

        // The pointer over a card's center or over a gap's middle gives the widest rows; try every one.
        double pitch = cardWidth + gap;
        double most = 0;
        for (int i = 0; i < 2 * count; i++)
        {
            double focus = (cardWidth / 2) + (i * pitch / 2);
            double growth = 0;
            for (int j = 0; j < count; j++)
            {
                growth += cardWidth * (Scale(j, focus, cardWidth, pitch, magnification, radius) - 1);
            }

            most = Math.Max(most, growth);
        }

        return most;
    }

    /// <summary>
    /// Lays out a magnified row (Dock-style): each card grows by how close its resting center is to the pointer,
    /// smoothly falling off to its resting size <paramref name="radius"/> cards away. With the focus on a card's resting
    /// center, that card grows around it, so the card you point at stays under the pointer as it grows; as the focus
    /// glides between cards, every card moves one way, smoothly, and cards beyond the magnified ones stay still. The row is
    /// kept between <paramref name="minLeft"/> and <paramref name="maxRight"/>.
    /// </summary>
    /// <param name="count">How many cards.</param>
    /// <param name="origin">The resting row's left edge.</param>
    /// <param name="cardWidth">The resting card width.</param>
    /// <param name="gap">The space between cards (it doesn't grow).</param>
    /// <param name="magnification">How much the card under the pointer grows; 1 gives the resting row.</param>
    /// <param name="radius">How far magnification reaches on each side of the pointer, in cards.</param>
    /// <param name="focus">The pointer's position along the row.</param>
    /// <param name="minLeft">The leftmost the row may start.</param>
    /// <param name="maxRight">The rightmost the row may end.</param>
    /// <returns>Each card's place and width, in order.</returns>
    public static IReadOnlyList<StripSlot> Magnify(
        int count,
        double origin,
        double cardWidth,
        double gap,
        double magnification,
        double radius,
        double focus,
        double minLeft,
        double maxRight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var resting = new StripSlot[count];
        for (int i = 0; i < count; i++)
        {
            resting[i] = new StripSlot(origin + (i * (cardWidth + gap)), cardWidth);
        }

        return Magnify(resting, cardWidth + gap, magnification, radius, focus, minLeft, maxRight);
    }

    /// <summary>
    /// Lays out a magnified row whose cards rest at the given places and widths rather than evenly spaced and equal, such
    /// as a row where a removed card is shrinking away. Otherwise the same as the evenly spaced overload: each card grows
    /// by how close its resting center is to the pointer, the spaces between cards keep their width, and a card with the
    /// focus on its resting center grows around it.
    /// </summary>
    /// <param name="resting">Each card's resting place and width, in order.</param>
    /// <param name="pitch">A usual card's width plus the usual space between cards (how far magnification reaches is
    /// <paramref name="radius"/> of these).</param>
    /// <param name="magnification">How much the card under the pointer grows; 1 gives the resting row.</param>
    /// <param name="radius">How far magnification reaches on each side of the pointer, in cards.</param>
    /// <param name="focus">The pointer's position along the row.</param>
    /// <param name="minLeft">The leftmost the row may start.</param>
    /// <param name="maxRight">The rightmost the row may end.</param>
    /// <returns>Each card's place and width, in order.</returns>
    public static IReadOnlyList<StripSlot> Magnify(
        IReadOnlyList<StripSlot> resting,
        double pitch,
        double magnification,
        double radius,
        double focus,
        double minLeft,
        double maxRight)
    {
        ArgumentNullException.ThrowIfNull(resting);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        int count = resting.Count;
        if (count == 0)
        {
            return [];
        }

        double origin = resting[0].Left;
        var widths = new double[count];
        double growth = 0;
        for (int i = 0; i < count; i++)
        {
            var slot = resting[i];
            widths[i] = magnification <= 1 ? slot.Width : slot.Width * Scale(slot.Left + (slot.Width / 2), focus, pitch, magnification, radius);
            growth += widths[i] - slot.Width;
        }

        double span = resting[count - 1].Right - origin;
        double total = span + growth;
        double left = origin - GrowthBefore(resting, widths, pitch, radius, focus);
        left = maxRight - total < minLeft ? (minLeft + maxRight - total) / 2 : Math.Clamp(left, minLeft, maxRight - total);
        if (magnification <= 1)
        {
            left = origin;
        }

        var slots = new StripSlot[count];
        double grown = 0;
        for (int i = 0; i < count; i++)
        {
            slots[i] = new StripSlot(left + (resting[i].Left - origin) + grown, widths[i]);
            grown += widths[i] - resting[i].Width;
        }

        return slots;
    }

    /// <summary>
    /// Gets how much of the row's growth goes before (left of) the focus, which sets where the magnified row starts. Cards
    /// whose resting center is half a card or more before the focus count fully, those half a card or more after it not
    /// at all, and the card under the focus counts by <see cref="ShareBefore"/>. With the focus on a card's center, half
    /// that card's growth counts, so the card is centered there (and grows around the pointer); between centers, the
    /// share keeps cards beyond the magnified ones still, so a focus gliding from card to card moves every card one way,
    /// smoothly. (Keeping the resting point under the focus fixed, with the spaces between cards not growing, made the
    /// whole row jolt back and forth each time a gliding focus crossed a space: overview-ux.md §3.1.)
    /// </summary>
    /// <param name="resting">Each card's resting place and width, in order.</param>
    /// <param name="widths">Each card's magnified width.</param>
    /// <param name="pitch">A usual card's width plus the usual space between cards.</param>
    /// <param name="radius">How far magnification reaches on each side of the focus, in cards.</param>
    /// <param name="focus">The focus, along the resting row.</param>
    /// <returns>The growth before the focus.</returns>
    private static double GrowthBefore(IReadOnlyList<StripSlot> resting, double[] widths, double pitch, double radius, double focus)
    {
        double before = 0;
        for (int i = 0; i < resting.Count; i++)
        {
            double center = resting[i].Left + (resting[i].Width / 2);
            before += (widths[i] - resting[i].Width) * ShareBefore((focus - center) / pitch, radius);
        }

        return before;
    }

    /// <summary>
    /// Gets how much of a card's growth counts as before the focus, for a focus <paramref name="past"/> cards past the
    /// card's center: 0 half a card or more before it, 1 half a card or more past it, and in between the share that keeps
    /// the growth before the focus exactly half of an evenly spaced row's (its total doesn't change as the focus moves,
    /// so cards beyond the magnified ones then never move). It runs from 0 to 1 almost evenly.
    /// </summary>
    /// <param name="past">How far the focus is past the card's center, in cards.</param>
    /// <param name="radius">How far magnification reaches on each side of the focus, in cards.</param>
    /// <returns>The share, from 0 to 1.</returns>
    private static double ShareBefore(double past, double radius)
    {
        if (past <= -0.5)
        {
            return 0;
        }

        if (past >= 0.5)
        {
            return 1;
        }

        // In an evenly spaced row, the cards after this one grow by Bump(j - past) each, those before it by Bump(j + past):
        // this card's share makes the growth before the focus half the total.
        double here = Bump(past, radius);
        if (here <= 0)
        {
            return past + 0.5; // Magnification too narrow to reach a card's edge: no growth beside it to balance.
        }

        double after = 0;
        double before = 0;
        for (int j = 1; j <= radius + 1; j++)
        {
            after += Bump(j - past, radius);
            before += Bump(j + past, radius);
        }

        return Math.Clamp(0.5 + ((after - before) / (2 * here)), 0, 1);
    }

    /// <summary>How much a card grows, from 0 (not at all) to 1 (fully), <paramref name="distance"/> cards from the focus.</summary>
    private static double Bump(double distance, double radius)
    {
        double t = Math.Abs(distance) / radius;
        return t >= 1 ? 0 : (Math.Cos(Math.PI * t) + 1) / 2;
    }

    /// <summary>How much card <paramref name="index"/> grows for a pointer at <paramref name="focus"/> (row coordinates).</summary>
    private static double Scale(int index, double focus, double cardWidth, double pitch, double magnification, double radius) =>
        Scale((index * pitch) + (cardWidth / 2), focus, pitch, magnification, radius);

    /// <summary>How much a card resting with its center at <paramref name="center"/> grows for a pointer at <paramref name="focus"/>.</summary>
    private static double Scale(double center, double focus, double pitch, double magnification, double radius)
    {
        double t = Math.Abs(center - focus) / (radius * pitch);
        return t >= 1 ? 1 : 1 + ((magnification - 1) * (Math.Cos(Math.PI * t) + 1) / 2);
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

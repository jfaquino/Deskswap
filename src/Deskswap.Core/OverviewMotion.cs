namespace Deskswap.Core;

/// <summary>A rectangle in fractional pixels or DIPs, for motion that moves by less than a pixel per frame.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct MotionRect(double X, double Y, double Width, double Height)
{
    /// <summary>Gets the right edge.</summary>
    public double Right => X + Width;

    /// <summary>Gets the bottom edge.</summary>
    public double Bottom => Y + Height;

    /// <summary>Converts a whole-pixel rectangle.</summary>
    /// <param name="r">The rectangle.</param>
    /// <returns>The same rectangle.</returns>
    public static MotionRect From(ScreenRect r) => new(r.Left, r.Top, r.Width, r.Height);

    /// <summary>Gets the rectangle a fraction of the way from <paramref name="a"/> to <paramref name="b"/>.</summary>
    /// <param name="a">The start.</param>
    /// <param name="b">The end.</param>
    /// <param name="t">How far along: 0 is <paramref name="a"/>, 1 is <paramref name="b"/>.</param>
    /// <returns>The rectangle, never narrower or lower than one unit.</returns>
    public static MotionRect Lerp(MotionRect a, MotionRect b, double t) => new(
        a.X + ((b.X - a.X) * t),
        a.Y + ((b.Y - a.Y) * t),
        Math.Max(1, a.Width + ((b.Width - a.Width) * t)),
        Math.Max(1, a.Height + ((b.Height - a.Height) * t)));

    /// <summary>Returns this rectangle scaled about its center.</summary>
    /// <param name="factor">The scale (1 keeps it).</param>
    /// <returns>The scaled rectangle.</returns>
    public MotionRect ScaleAboutCenter(double factor)
    {
        double width = Width * factor;
        double height = Height * factor;
        return new MotionRect(X + ((Width - width) / 2), Y + ((Height - height) / 2), width, height);
    }

    /// <summary>Returns this rectangle moved by an offset.</summary>
    /// <param name="dx">The horizontal offset.</param>
    /// <param name="dy">The vertical offset.</param>
    /// <returns>The moved rectangle.</returns>
    public MotionRect Offset(double dx, double dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>Rounds to whole pixels, as the compositor places a preview.</summary>
    /// <returns>The rectangle on whole pixels, at least one pixel wide and high.</returns>
    public ScreenRect Round() => ScreenRect.FromSize(
        (int)Math.Round(X),
        (int)Math.Round(Y),
        Math.Max(1, (int)Math.Round(Width)),
        Math.Max(1, (int)Math.Round(Height)));
}

/// <summary>A monitor that zooms into the desktop it now shows when a desktop is chosen in the overview.</summary>
/// <param name="Monitor">The monitor.</param>
/// <param name="Desktop">The desktop it zooms into: its card on this monitor's strip grows into the desktop.</param>
public sealed record OverviewZoom(MonitorId Monitor, DesktopId Desktop);

/// <summary>
/// Where a desktop's card is drawn: a monitor shrunk onto it, so a window's place on that monitor maps to its spot in
/// the card (overview-ux.md §7, "Choose a desktop").
/// </summary>
/// <param name="Card">The card's visible rectangle.</param>
/// <param name="OriginX">Where the monitor's left edge lands, in the card's units.</param>
/// <param name="OriginY">Where the monitor's top edge lands.</param>
/// <param name="Scale">How many of the card's units one pixel of the monitor takes.</param>
public readonly record struct CardFrame(MotionRect Card, double OriginX, double OriginY, double Scale)
{
    /// <summary>Gets where a window is drawn in the card.</summary>
    /// <param name="window">The window, relative to the top-left corner of the monitor the card shows.</param>
    /// <returns>Its rectangle in the card.</returns>
    public MotionRect Place(ScreenRect window) =>
        new(OriginX + (window.Left * Scale), OriginY + (window.Top * Scale), window.Width * Scale, window.Height * Scale);

    /// <summary>
    /// Gets a card frame standing in for a card that can't be measured (e.g. the strip still collapsed to names): a
    /// card of a given size, with the monitor's shape, centered on a point.
    /// </summary>
    /// <param name="centerX">The center's x.</param>
    /// <param name="centerY">The center's y.</param>
    /// <param name="width">The card's width.</param>
    /// <param name="monitorWidth">The width of the monitor the card shows, in pixels.</param>
    /// <param name="monitorHeight">Its height.</param>
    /// <returns>The frame.</returns>
    public static CardFrame Around(double centerX, double centerY, double width, int monitorWidth, int monitorHeight)
    {
        double scale = width / Math.Max(1, monitorWidth);
        double height = monitorHeight * scale;
        var card = new MotionRect(centerX - (width / 2), centerY - (height / 2), width, height);
        return new CardFrame(card, card.X, card.Y, scale);
    }
}

/// <summary>
/// The overview's motions when its desktop changes (overview-ux.md §7): zooming into a chosen desktop, and the window
/// area's cross-slide when the shown desktop changes while it stays open. Pure and deterministic.
/// </summary>
public static class OverviewMotion
{
    /// <summary>How long the chosen card takes to grow into the desktop, in milliseconds.</summary>
    public const double ZoomMs = 300;

    /// <summary>How long the strip and the current desktop's tiles take to fade out while the zoom runs.</summary>
    public const double LeaveMs = 150;

    /// <summary>
    /// How long the real desktop (wallpaper and icons) takes to fade in at the end of a zoom: over its last part, so the
    /// icons appear softly instead of all at once as the overview goes.
    /// </summary>
    public const double DesktopFadeMs = 150;

    /// <summary>How small the current desktop's tiles sink as they fade out.</summary>
    public const double SinkScale = 0.95;

    /// <summary>How long the crossfade that replaces the zoom takes when Windows "Animation effects" is off.</summary>
    public const double CrossfadeMs = 150;

    /// <summary>
    /// How long the window area's cross-slide takes when the desktop changes while the overview stays open. On the
    /// decelerate curve, most of the way is covered in the first 100 ms and the last 200 ms are a soft ease-out (the
    /// owner found 200 ms in all stopped too abruptly).
    /// </summary>
    public const double CrossSlideMs = 300;

    /// <summary>How long the outgoing tiles fade instead, when Windows "Animation effects" is off.</summary>
    public const double CrossFadeOutMs = 100;

    /// <summary>
    /// How long an arrived tile's live preview takes to fade in over the picture it slid in as, so the change from
    /// picture to live window never pops.
    /// </summary>
    public const double PreviewFadeInMs = 200;

    /// <summary>
    /// Gets the monitors that zoom when a desktop is chosen in the overview: each monitor that shows another desktop
    /// afterwards zooms into it, from that desktop's card on its own strip (a swap zooms on both monitors). The other
    /// monitors close as usual. Choosing the desktop a monitor already shows changes nothing, so nothing zooms.
    /// </summary>
    /// <param name="before">The desktops before the switch, as <see cref="DesktopPool.GetDesktops"/> returned them.</param>
    /// <param name="after">The desktops after it.</param>
    /// <returns>The zooms, in monitor order of <paramref name="after"/>.</returns>
    public static IReadOnlyList<OverviewZoom> Zooms(IReadOnlyList<DesktopInfo> before, IReadOnlyList<DesktopInfo> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var shownAfter = after.Where(d => d.ShownOn is not null).ToDictionary(d => d.ShownOn!.Value, d => d.Id);
        return [.. DesktopSlides.Plan(before, after, enabled: true).Select(s => new OverviewZoom(s.Monitor, shownAfter[s.Monitor]))];
    }

    /// <summary>
    /// Gets which way the window area slides when the overview stays open and a monitor's desktop changes: as the
    /// desktop slide (design §6.2), left when going to a higher desktop number.
    /// </summary>
    /// <param name="fromNumber">The number of the desktop shown before.</param>
    /// <param name="toNumber">The number the desktop shown now had before the change; <see langword="null"/> for a new desktop (it goes at the end).</param>
    /// <returns>The direction.</returns>
    public static SlideDirection CrossSlideDirection(int fromNumber, int? toNumber) =>
        (toNumber ?? int.MaxValue) > fromNumber ? SlideDirection.Left : SlideDirection.Right;

    /// <summary>Gets the horizontal offset a window area's content travels in a cross-slide.</summary>
    /// <param name="direction">Which way the content moves.</param>
    /// <param name="distance">How far, e.g. the monitor's width.</param>
    /// <param name="incoming">The new desktop's tiles (they arrive from this far away) rather than the old one's (they leave this far).</param>
    /// <returns>The offset: where incoming tiles start, or where outgoing tiles end.</returns>
    public static double CrossSlideOffset(SlideDirection direction, double distance, bool incoming)
    {
        double leaving = direction == SlideDirection.Left ? -distance : distance;
        return incoming ? -leaving : leaving;
    }

    /// <summary>
    /// Gets a value indicating whether a tile sliding out of the window area has left the screen: its whole width, moved
    /// this far, lies beyond an edge of the monitor. The cross-slide's curve has the leaving tiles gone well before its
    /// end; from then on they are nothing to draw, and are let go (a frame with nothing to draw comes on the UI
    /// framework's idle timer, not at the screen's rate).
    /// </summary>
    /// <param name="left">The left edge of everything the tile draws (shadow and caption included) before it moved.</param>
    /// <param name="right">Its right edge.</param>
    /// <param name="moved">How far it has moved so far (negative to the left).</param>
    /// <param name="width">The monitor's width, in the same units; the screen spans 0 to it.</param>
    /// <returns><see langword="true"/> once nothing of it is on the screen.</returns>
    public static bool HasLeftScreen(double left, double right, double moved, double width) =>
        right + moved <= 0 || left + moved >= width;

    /// <summary>
    /// Gets how far into a cross-slide the first of the arriving tiles reaches the screen: they start a monitor's width
    /// beside their places, so with nothing leaving (the slide comes from an empty desktop) its first frames would have
    /// nothing on screen to move. Those frames come on the UI framework's idle timer, not at the screen's rate, and the
    /// tiles then showed up a step too far in; started this far along, the slide's first frame has a tile entering.
    /// </summary>
    /// <param name="spans">Where each arriving tile draws across the screen once in its place (left and right edge).</param>
    /// <param name="offset">How far beside their places they start, from <see cref="CrossSlideOffset"/> (incoming).</param>
    /// <param name="width">The monitor's width, in the same units.</param>
    /// <returns>The time in milliseconds, whole; 0 if one is on screen from the start or there are none.</returns>
    public static double ArrivalLeadMs(IReadOnlyList<(double Left, double Right)> spans, double offset, double width)
    {
        ArgumentNullException.ThrowIfNull(spans);
        if (spans.Count == 0)
        {
            return 0;
        }

        for (int ms = 0; ms < CrossSlideMs; ms++)
        {
            double away = offset * (1 - Decelerate(ms / CrossSlideMs));
            if (spans.Any(s => !HasLeftScreen(s.Left, s.Right, away, width)))
            {
                return ms;
            }
        }

        return 0; // Never on screen, even in place: nothing to gain.
    }

    /// <summary>
    /// The "decelerate" ease the overview's motions use (overview-ux.md §7): starts at speed and slows into place.
    /// </summary>
    /// <param name="t">Time, from 0 to 1 (clamped).</param>
    /// <returns>Progress, from 0 to 1.</returns>
    public static double Decelerate(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return 1 - Math.Pow(1 - t, 3);
    }

    /// <summary>Gets how far along a timed motion is.</summary>
    /// <param name="elapsedMs">Time since its first frame.</param>
    /// <param name="durationMs">Its duration; 0 or less means already done.</param>
    /// <returns>From 0 to 1.</returns>
    public static double Fraction(double elapsedMs, double durationMs) =>
        durationMs <= 0 ? 1 : Math.Clamp(elapsedMs / durationMs, 0, 1);

    /// <summary>
    /// Gets where a zooming window is drawn: from its spot in the card to its real place, on the zoom's ease.
    /// </summary>
    /// <param name="inCard">Its rectangle in the card when the zoom starts.</param>
    /// <param name="real">Its real place on the monitor.</param>
    /// <param name="elapsedMs">Time since the zoom's first frame.</param>
    /// <returns>Its rectangle now; exactly <paramref name="real"/> once the zoom is over.</returns>
    public static MotionRect ZoomStep(MotionRect inCard, MotionRect real, double elapsedMs)
    {
        double t = Fraction(elapsedMs, ZoomMs);
        return t >= 1 ? real : MotionRect.Lerp(inCard, real, Decelerate(t));
    }

    /// <summary>Gets a leaving tile's rectangle and opacity while the zoom runs: it sinks to 0.95 and fades out.</summary>
    /// <param name="tile">The tile's rectangle when the zoom starts.</param>
    /// <param name="elapsedMs">Time since the zoom's first frame.</param>
    /// <param name="sink">Whether it sinks (with animation effects off it only fades).</param>
    /// <returns>Its rectangle and opacity now.</returns>
    public static (MotionRect Rect, double Opacity) LeaveStep(MotionRect tile, double elapsedMs, bool sink = true)
    {
        double t = Fraction(elapsedMs, LeaveMs);
        double scale = sink ? 1 - ((1 - SinkScale) * Decelerate(t)) : 1;
        return (tile.ScaleAboutCenter(scale), 1 - t);
    }
}

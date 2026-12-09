namespace Deskswap.Core;

/// <summary>One read of the screen that serves the pictures of one or more areas.</summary>
/// <param name="Capture">The screen rectangle to read: the smallest one around its areas.</param>
/// <param name="Members">The indexes of the areas it serves, in ascending order.</param>
public sealed record CaptureGroup(ScreenRect Capture, IReadOnlyList<int> Members);

/// <summary>
/// Decides how to read the screen for pictures of several areas at once, such as both monitors of a swap (design §6.2,
/// §12). Every read of the screen waits for the compositor first, about a frame, whatever its size; so neighbouring
/// areas are read together, as one rectangle around them, when that reads few pixels outside them.
/// </summary>
public static class CaptureGroups
{
    /// <summary>
    /// The share of extra pixels a combined read may take, beyond those of the areas it serves (10%: two monitors side
    /// by side with equal work areas waste none; one taller than the other, a little).
    /// </summary>
    public const double DefaultMaxExtra = 0.1;

    /// <summary>Groups areas into reads of the screen.</summary>
    /// <param name="areas">The areas, in screen pixels. Empty ones get a group of their own (its read fails).</param>
    /// <param name="maxExtra">The share of extra pixels a combined read may take (0 merges only areas that tile exactly).</param>
    /// <returns>The reads, each area in exactly one, ordered by their first area.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="areas"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxExtra"/> is negative.</exception>
    public static IReadOnlyList<CaptureGroup> Plan(IReadOnlyList<ScreenRect> areas, double maxExtra = DefaultMaxExtra)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentOutOfRangeException.ThrowIfNegative(maxExtra);
        var groups = areas.Select((area, index) => (Capture: area, Members: new List<int> { index }, Pixels: Pixels(area))).ToList();
        while (true)
        {
            int bestLeft = -1;
            int bestRight = -1;
            long bestExtra = long.MaxValue;
            for (int i = 0; i < groups.Count; i++)
            {
                for (int j = i + 1; j < groups.Count; j++)
                {
                    if (groups[i].Pixels == 0 || groups[j].Pixels == 0)
                    {
                        continue;
                    }

                    long served = groups[i].Pixels + groups[j].Pixels;
                    long extra = Pixels(Union(groups[i].Capture, groups[j].Capture)) - served;
                    if (extra <= maxExtra * served && extra < bestExtra)
                    {
                        (bestLeft, bestRight, bestExtra) = (i, j, extra);
                    }
                }
            }

            if (bestLeft < 0)
            {
                break;
            }

            var left = groups[bestLeft];
            var right = groups[bestRight];
            groups[bestLeft] = (Union(left.Capture, right.Capture), [.. left.Members.Concat(right.Members).Order()], left.Pixels + right.Pixels);
            groups.RemoveAt(bestRight);
        }

        return [.. groups.OrderBy(g => g.Members[0]).Select(g => new CaptureGroup(g.Capture, g.Members))];
    }

    private static long Pixels(ScreenRect area) => area.Width <= 0 || area.Height <= 0 ? 0 : (long)area.Width * area.Height;

    private static ScreenRect Union(ScreenRect a, ScreenRect b) =>
        new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
}

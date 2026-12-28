namespace Deskswap.Core;

/// <summary>Works out how many desktops go side by side where all of them are listed as cards.</summary>
public static class DesktopShelf
{
    /// <summary>
    /// Gets the number of columns: every desktop in one row if that leaves the cards big enough, and never cards so
    /// big that they compete with the monitors above them.
    /// </summary>
    /// <param name="width">The width of the space.</param>
    /// <param name="desktops">How many desktops there are.</param>
    /// <param name="minCard">The narrowest a card may be, with the gap beside it.</param>
    /// <param name="maxCard">The widest a card should be, with the gap beside it.</param>
    /// <returns>The number of columns, at least 1.</returns>
    public static int Columns(double width, int desktops, double minCard, double maxCard)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minCard);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCard, minCard);
        int most = Math.Max(1, (int)(width / minCard));
        int fewest = Math.Min(most, (int)Math.Ceiling(width / maxCard));
        return Math.Clamp(desktops, Math.Max(1, fewest), most);
    }
}

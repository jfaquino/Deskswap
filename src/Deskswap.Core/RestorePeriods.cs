namespace Deskswap.Core;

/// <summary>The restore periods Settings offers (<see cref="DeskswapSettings.RestorePeriod"/>).</summary>
public static class RestorePeriods
{
    private static readonly TimeSpan[] Usual =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(30),
    ];

    /// <summary>
    /// Lists the periods to offer, shortest first: the usual ones and the current one, which the settings file may set
    /// to any value, so opening Settings never changes it.
    /// </summary>
    /// <param name="current">The current period.</param>
    /// <returns>The periods, without repeats.</returns>
    public static IReadOnlyList<TimeSpan> Offered(TimeSpan current) => [.. Usual.Append(current).Distinct().Order()];
}

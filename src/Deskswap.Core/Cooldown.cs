namespace Deskswap.Core;

/// <summary>
/// Lets an action run at most once per period, e.g. adding desktops from the overview (overview-ux.md §5), so that
/// clicking <c>+</c> repeatedly or holding a key can't pile up work. Time is passed in, so it is deterministic and needs
/// no timer. Not thread-safe; use it on the UI thread.
/// </summary>
/// <param name="period">How long after an action the next one is refused.</param>
public sealed class Cooldown(TimeSpan period)
{
    private TimeSpan? _readyAt;

    /// <summary>Gets how long after an action the next one is refused.</summary>
    public TimeSpan Period { get; } = period > TimeSpan.Zero
        ? period
        : throw new ArgumentOutOfRangeException(nameof(period), period, "The period must be positive.");

    /// <summary>Starts the action if the previous one is long enough ago.</summary>
    /// <param name="now">The current time, from any monotonic clock (the same one every call).</param>
    /// <returns><see langword="true"/> if the action may run now (the period starts again); otherwise <see langword="false"/>.</returns>
    public bool TryStart(TimeSpan now)
    {
        if (_readyAt is { } ready && now < ready)
        {
            return false;
        }

        _readyAt = now + Period;
        return true;
    }

    /// <summary>Gets how long until the action may run again.</summary>
    /// <param name="now">The current time, from the clock passed to <see cref="TryStart"/>.</param>
    /// <returns>The time left; <see cref="TimeSpan.Zero"/> when it is ready.</returns>
    public TimeSpan Remaining(TimeSpan now) => _readyAt is { } ready && now < ready ? ready - now : TimeSpan.Zero;
}

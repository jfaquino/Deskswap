namespace Deskswap.Core;

/// <summary>
/// A damped spring, for motion that follows a moving target smoothly (overview-ux.md §7): when the target jumps, the
/// value keeps its velocity and bends toward the new target instead of restarting, so retargeted motion never looks
/// mechanical. Pure and deterministic; the caller passes the time step.
/// </summary>
public static class Spring
{
    /// <summary>The largest step integrated at once; longer frames are split, so a slow frame can't destabilize it.</summary>
    private const double MaxStep = 1.0 / 240;

    /// <summary>Advances a value toward a target.</summary>
    /// <param name="value">The current value.</param>
    /// <param name="velocity">The current velocity, in units per second.</param>
    /// <param name="target">Where the value is pulled to.</param>
    /// <param name="frequency">The spring's natural frequency, in radians per second (higher is faster; a critically
    /// damped spring is within 1 % of the target after about 6.6 / frequency seconds).</param>
    /// <param name="damping">The damping ratio: 1 arrives without overshoot, below 1 overshoots a little.</param>
    /// <param name="seconds">How much time passes.</param>
    /// <returns>The new value and velocity.</returns>
    public static (double Value, double Velocity) Step(double value, double velocity, double target, double frequency, double damping, double seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        ArgumentOutOfRangeException.ThrowIfNegative(damping);
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        while (seconds > 0)
        {
            double dt = Math.Min(seconds, MaxStep);
            double acceleration = (frequency * frequency * (target - value)) - (2 * damping * frequency * velocity);
            velocity += acceleration * dt; // Semi-implicit Euler: stable for these stiffnesses at this step size.
            value += velocity * dt;
            seconds -= dt;
        }

        return (value, velocity);
    }

    /// <summary>Gets a value indicating whether a value has come to rest at its target.</summary>
    /// <param name="value">The value.</param>
    /// <param name="velocity">Its velocity, in units per second.</param>
    /// <param name="target">The target.</param>
    /// <param name="tolerance">How close counts as there (the velocity must be below 10 tolerances per second).</param>
    /// <returns><see langword="true"/> if it is at rest.</returns>
    public static bool IsSettled(double value, double velocity, double target, double tolerance) =>
        Math.Abs(target - value) <= tolerance && Math.Abs(velocity) <= tolerance * 10;
}

using System.Diagnostics;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.Ui.Slide;

/// <summary>
/// The rule for when a switch's new windows can be shown as they really are (design §6.2): the switch has landed
/// (hiding and showing are asynchronous, each app does it when it gets to it), then the windows get two more frames
/// and 30 ms to paint. Shared by the desktop slide, which captures the new desktop then, and the overview's zoom, whose
/// live previews take over from the card pictures then (overview-ux.md §9).
/// </summary>
internal static class PaintWait
{
    /// <summary>Once the switch has landed, the new windows get at least this long, and two frames, to paint.</summary>
    public const double PaintDelayMs = 30;

    /// <summary>The frames the new windows get to paint once the switch has landed.</summary>
    public const int PaintDelayFrames = 2;

    /// <summary>
    /// The longest wait for the switch to land: an app that doesn't hide or show its window by then (it isn't
    /// responding) is taken as it is, so nothing hangs on it.
    /// </summary>
    public const double MaxLandingMs = 250;

    /// <summary>
    /// The wait for painting is cut short this long after the switch: a switch that is slow to land has already given
    /// its windows time to paint.
    /// </summary>
    public const double MaxAwaitingMs = 150;

    /// <summary>Gets a value indicating whether the wait for a switch to land is over.</summary>
    /// <param name="landing">What the switch changed; <see langword="null"/> when nothing is known (taken as landed).</param>
    /// <param name="startedAt">When the switch was made, as a <see cref="Stopwatch"/> timestamp.</param>
    /// <param name="now">Now.</param>
    /// <returns><see langword="true"/> once it landed, or once it was given up on.</returns>
    public static bool IsLanded(SwitchLanding? landing, long startedAt, long now) =>
        landing?.HasLanded() != false || Stopwatch.GetElapsedTime(startedAt, now).TotalMilliseconds >= MaxLandingMs;

    /// <summary>Gets a value indicating whether a switch's new windows have had their time to paint.</summary>
    /// <param name="startedAt">When the switch was made.</param>
    /// <param name="landedAt">When it landed; 0 if it hasn't.</param>
    /// <param name="framesWaited">How many frames were drawn since it landed.</param>
    /// <param name="now">Now.</param>
    /// <returns><see langword="true"/> once they have.</returns>
    public static bool HasPainted(long startedAt, long landedAt, int framesWaited, long now) =>
        landedAt != 0
        && ((framesWaited >= PaintDelayFrames && Stopwatch.GetElapsedTime(landedAt, now).TotalMilliseconds >= PaintDelayMs)
            || Stopwatch.GetElapsedTime(startedAt, now).TotalMilliseconds >= MaxAwaitingMs);
}

/// <summary>
/// One switch's wait, checked once per frame: <see cref="PaintWait"/> for a caller with a single switch to follow.
/// Use from one thread.
/// </summary>
/// <param name="landing">What the switch changed.</param>
/// <param name="startedAt">When the switch was made, as a <see cref="Stopwatch"/> timestamp.</param>
internal sealed class PaintGate(SwitchLanding landing, long startedAt)
{
    private long _landedAt;
    private int _framesWaited;
    private long _lastFrame;
    private bool _open;

    /// <summary>Checks the wait at a frame; call once per frame drawn (a second call for the same frame counts once).</summary>
    /// <param name="now">The frame's <see cref="Stopwatch"/> timestamp.</param>
    /// <returns><see langword="true"/> once the new windows have had their time to paint; it stays open from then on.</returns>
    public bool IsOpen(long now)
    {
        if (_open || now == _lastFrame)
        {
            return _open;
        }

        _lastFrame = now;
        if (_landedAt == 0 && PaintWait.IsLanded(landing, startedAt, now))
        {
            _landedAt = now;
        }

        _open = PaintWait.HasPainted(startedAt, _landedAt, _framesWaited, now);
        if (_landedAt != 0)
        {
            _framesWaited++;
        }

        return _open;
    }
}

/// <summary>The windows a switch hid and showed: it has landed when they are all hidden and shown.</summary>
/// <param name="hidden">The windows it hid.</param>
/// <param name="shown">The windows it showed.</param>
internal sealed class SwitchLanding(WindowId[] hidden, WindowId[] shown)
{
    private readonly Dictionary<uint, long> _startTimes = [];

    private WindowId[] Hidden => hidden;

    private WindowId[] Shown => shown;

    /// <summary>
    /// The landing of this switch followed by another: each window as the later one leaves it (a window the first
    /// showed and the second hides must be hidden).
    /// </summary>
    /// <param name="next">The later switch.</param>
    /// <returns>Both together.</returns>
    public SwitchLanding Then(SwitchLanding next) => new(
        [.. hidden.Where(w => Array.IndexOf(next.Shown, w) < 0).Concat(next.Hidden).Distinct()],
        [.. shown.Where(w => Array.IndexOf(next.Hidden, w) < 0).Concat(next.Shown).Distinct()]);

    /// <summary>Gets a value indicating whether every window is as the switch left it (closed windows count).</summary>
    /// <returns><see langword="true"/> once it has landed.</returns>
    public bool HasLanded() =>
        Array.TrueForAll(hidden, w => !WindowInspector.IsVisible((nint)w.Handle))
        && Array.TrueForAll(shown, w => WindowInspector.IsVisible((nint)w.Handle) || !WindowInspector.IsAlive(w, _startTimes));
}

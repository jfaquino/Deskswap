using System.Diagnostics;
using System.Globalization;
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

    /// <summary>
    /// While a window the switch showed still looks undrawn (only its background, or its title bar, where it had content
    /// before it was hidden, <see cref="WindowDetail"/>), the wait goes on until this long after the switch; then the
    /// window is shown as it is.
    /// </summary>
    public const double MaxDrawWaitMs = 300;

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
/// <param name="drawnBefore">
/// The shown windows that had content in their pictures from before they were hidden, and where: the gate also waits,
/// up to <see cref="PaintWait.MaxDrawWaitMs"/>, until none of them looks undrawn (<see cref="DrawWatch"/>).
/// </param>
internal sealed class PaintGate(SwitchLanding landing, long startedAt, IReadOnlyList<(WindowId Window, WindowDetail Before)>? drawnBefore = null)
{
    private DrawWatch? _watch;
    private long _landedAt;
    private int _framesWaited;
    private long _lastFrame;
    private bool _open;

    /// <summary>Checks the wait at a frame; call once per frame drawn (a second call for the same frame counts once).</summary>
    /// <param name="now">The frame's <see cref="Stopwatch"/> timestamp.</param>
    /// <param name="mayWatch">
    /// Whether the watch for undrawn windows may start now. Each of its rounds has the compositor draw every window it
    /// checks (<see cref="DrawWatch"/>), which costs the screen a frame; a caller that can't show the windows before
    /// some motion ends holds it off until then, so that frame falls where nothing moves. Its time limit still counts
    /// from the switch.
    /// </param>
    /// <returns><see langword="true"/> once the new windows have had their time to paint; it stays open from then on.</returns>
    public bool IsOpen(long now, bool mayWatch = true)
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
        if (_open && drawnBefore is { Count: > 0 })
        {
            // Only now: before the switch has landed a window may not be on screen yet, and isn't drawn for that.
            if (_watch is null && mayWatch)
            {
                _watch = new DrawWatch(drawnBefore, startedAt);
            }

            _open = _watch?.IsOver == true;
        }

        if (_landedAt != 0)
        {
            _framesWaited++;
        }

        return _open;
    }

    /// <summary>Gets what the wait for windows to draw came to, for the log; empty if there was none.</summary>
    public string DrawNote => _watch?.Note ?? string.Empty;
}

/// <summary>
/// Watches windows a switch showed until none looks undrawn any more (<see cref="WindowDetail"/>), on a thread of its
/// own: each window draws its picture on request (<see cref="ScreenCapture.CaptureWindow"/>), a few milliseconds each,
/// which the overview's animation can't spare. Gives up <see cref="PaintWait.MaxDrawWaitMs"/> after the switch.
/// </summary>
internal sealed class DrawWatch
{
    /// <summary>The width the pictures are taken at: about a card's, like the earlier pictures they are compared with.</summary>
    private const int PictureWidth = 360;

    private volatile bool _over;
    private volatile string _note = string.Empty;

    /// <summary>Starts watching.</summary>
    /// <param name="windows">The windows, with their detail before they were hidden.</param>
    /// <param name="startedAt">When the switch was made, as a <see cref="Stopwatch"/> timestamp.</param>
    public DrawWatch(IReadOnlyList<(WindowId Window, WindowDetail Before)> windows, long startedAt)
    {
        var pending = windows.ToList();
        _ = Task.Run(() => Watch(pending, startedAt));
    }

    /// <summary>Gets a value indicating whether the wait is over: every window drew, or it was given up on.</summary>
    public bool IsOver => _over;

    /// <summary>Gets what it came to, for the log, once it is over.</summary>
    public string Note => _note;

    private void Watch(List<(WindowId Window, WindowDetail Before)> pending, long startedAt)
    {
        int rounds = 0;
        try
        {
            while (true)
            {
                pending.RemoveAll(w => !LooksUndrawn(w.Window, w.Before));
                double elapsed = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
                if (pending.Count == 0 || elapsed >= PaintWait.MaxDrawWaitMs)
                {
                    _note = pending.Count > 0
                        ? string.Create(CultureInfo.InvariantCulture, $" Not drawn yet {elapsed:0} ms after the switch, shown as they were: {string.Join(", ", pending.Select(w => AppName(w.Window)))}.")
                        : rounds > 0
                            ? string.Create(CultureInfo.InvariantCulture, $" Waited until {elapsed:0} ms after the switch for windows to draw.")
                            : string.Empty;
                    return;
                }

                rounds++;
                ScreenCapture.WaitForCompositor();
            }
        }
#pragma warning disable CA1031 // Cosmetic: whatever went wrong, the windows are shown as they are.
        catch (Exception)
#pragma warning restore CA1031
        {
            _note = " Could not tell whether the windows had drawn.";
        }
        finally
        {
            _over = true;
        }
    }

    /// <summary>Whether a window still looks undrawn; a window gone, hidden or minimized isn't waited for.</summary>
    private static bool LooksUndrawn(WindowId window, WindowDetail before)
    {
        nint handle = (nint)window.Handle;
        if (!WindowInspector.IsVisible(handle) || WindowInspector.IsMinimized(handle))
        {
            return false;
        }

        // A window that draws nothing on request (all black) may not have drawn yet either: waited for, up to the limit.
        var picture = ScreenCapture.CaptureWindow(handle, PictureWidth);
        return picture is null ? !WindowInspector.IsHung(handle) : WindowDetail.LooksUndrawn(before, picture.Detail(like: before));
    }

    private static string AppName(WindowId window) =>
        WindowInspector.GetAppPath(window) is { } path ? System.IO.Path.GetFileNameWithoutExtension(path) : WindowInspector.GetClassName((nint)window.Handle);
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

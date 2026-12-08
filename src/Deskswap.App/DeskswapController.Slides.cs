using System.Diagnostics;
using System.Globalization;
using Deskswap.Core;
using Deskswap.Core.Input;
using Deskswap.Platform;
using Deskswap.Ui.Slide;

namespace Deskswap.App;

/// <summary>
/// The slide animation when a monitor switches desktops from a shortcut (design §6.2, overview-ux.md §7): which
/// switches slide, the full-size picture each switching monitor is covered with right before the switch, and removing
/// it at once whenever anything else needs the screen.
/// </summary>
internal sealed partial class DeskswapController
{
    /// <summary>A cover just removed may still be in the frame on screen; captures wait for the next frame until then.</summary>
    private static readonly TimeSpan CoverLingers = TimeSpan.FromMilliseconds(100);

    private SlideAnimator? _slideAnimator;
    private long _coverRemovedAt;

    /// <summary>What the last slide cost before its switch, for the log line written when it ends.</summary>
    private string? _slideCost;

    private SlideAnimator Slides => _slideAnimator ??= CreateSlides();

    /// <summary>Gets a value indicating whether a slide's picture is on screen, or was moments ago.</summary>
    private bool CoverMayBeOnScreen =>
        _slideAnimator?.IsActive == true || (_coverRemovedAt != 0 && Stopwatch.GetElapsedTime(_coverRemovedAt) < CoverLingers);

    private SlideAnimator CreateSlides()
    {
        var slides = new SlideAnimator(SynchronizationContext.Current);
        slides.Measured += (_, line) =>
        {
            Log.Info(_slideCost is null ? line : $"{line} {_slideCost}");
            _slideCost = null;
        };
        slides.Failed += (_, ex) => Log.Error("The slide animation failed; its picture was taken off the screen.", ex);
        return slides;
    }

    /// <summary>
    /// Gets a value indicating whether a command's switch slides: going to a desktop, next/previous, adding one, and
    /// moving a window with the monitor following it. Removing a desktop doesn't (its windows stay on screen, merged
    /// into the desktop that takes its place), and neither do pinning or switches an app's window asks for (design §5.4:
    /// that window is on screen already).
    /// </summary>
    private static bool CommandSlides(ShortcutCommand command) => command is ShortcutCommand.PreviousDesktop or ShortcutCommand.NextDesktop
        or ShortcutCommand.GoToDesktop or ShortcutCommand.AddDesktop or ShortcutCommand.MoveWindowToPreviousDesktop
        or ShortcutCommand.MoveWindowToNextDesktop or ShortcutCommand.MoveWindowToDesktop;

    /// <summary>Takes every slide off the screen at once (a new shortcut, the overview, pause, displays changing, errors).</summary>
    private void FinishSlides()
    {
        try
        {
            if (_slideAnimator?.FinishAll() == true)
            {
                _coverRemovedAt = Stopwatch.GetTimestamp();
            }
        }
        catch (ObjectDisposedException)
        {
            // Shutting down: its thread took the covers away.
        }
    }

    /// <summary>
    /// The monitors that slide for a change: those whose desktop changed, unless the animation is off, the overview is
    /// open, or a full-screen window (a game or video, design §13) is leaving or arriving there.
    /// </summary>
    private List<DesktopSlide> PlanSlides(IReadOnlyList<DesktopInfo>? before, PoolChanges changes)
    {
        if (before is null || IsOverviewOpen || IsPaused || _displaysSettling)
        {
            return [];
        }

        var slides = DesktopSlides.Plan(before, _pool.GetDesktops(), _settings.SlideAnimation);
        if (slides.Count == 0)
        {
            return [];
        }

        var fullScreen = FullScreenMonitors(changes);
        return [.. slides.Where(s => _layout.TryGet(s.Monitor, out _) && !fullScreen.Contains(s.Monitor))];
    }

    /// <summary>The monitors a full-screen window is leaving or arriving on.</summary>
    private HashSet<MonitorId> FullScreenMonitors(PoolChanges changes)
    {
        var monitors = new HashSet<MonitorId>();
        foreach (var window in changes.Hide.Concat(changes.Show))
        {
            nint handle = (nint)window.Handle;
            if (_layout.MonitorOf(handle) is { } monitor && WindowInspector.IsFullScreen(handle, monitor.Bounds))
            {
                monitors.Add(monitor.Id);
                monitors.UnionWith(changes.Relocations.Where(r => r.Window == window).Select(r => r.To));
            }
        }

        return monitors;
    }

    /// <summary>
    /// Covers each sliding monitor's work area with its full-size picture, right before the switch, so the switch
    /// happens underneath. The covers take their own references to the pictures.
    /// </summary>
    private void CoverForSlides(List<SlideCover> covers, long capturedFrom)
    {
        if (covers.Count == 0)
        {
            return;
        }

        try
        {
            long covering = Stopwatch.GetTimestamp();
            int shown = Slides.Cover(covers);
            _indicators.BringToTop(); // A pill already on screen stays above the slide.
            _slideCost = shown == 0 ? null : string.Create(
                CultureInfo.InvariantCulture,
                $"Before the switch: pictures {Stopwatch.GetElapsedTime(capturedFrom, covering).TotalMilliseconds:0.0} ms, covers {Stopwatch.GetElapsedTime(covering).TotalMilliseconds:0.0} ms ({shown} monitors).");
        }
#pragma warning disable CA1031 // The slide is cosmetic: whatever went wrong, the switch goes on without it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Error("Could not start the slide animation; switching without it.", ex);
            FinishSlides();
        }
    }

    /// <summary>Starts the covers moving, right after the switch.</summary>
    private void StartSlides()
    {
        if (_slideAnimator?.IsActive == true)
        {
            _slideAnimator.Start();
        }
    }

    /// <summary>
    /// Window pictures for the overview's desktop cards still to be cut out of a slide's full-size picture: their
    /// frames were read before the switch hid them; the cutting waits until the switch is done.
    /// </summary>
    /// <param name="Image">The full-size picture (this holds its own reference).</param>
    /// <param name="Frames">Each window's frame, on screen, before it was hidden.</param>
    private sealed record PendingPictures(ScreenImage Image, List<(WindowId Window, ScreenRect Frame)> Frames);

    /// <summary>Cuts the windows' pictures out of slide pictures (card-sized), then releases them.</summary>
    private void CutPendingPictures(List<PendingPictures> pending)
    {
        foreach (var item in pending)
        {
            if (item.Image.Downscale(SnapshotWidth) is { } snapshot)
            {
                CutWindowImages(snapshot, item.Image.Source, item.Frames);
            }
        }
    }
}

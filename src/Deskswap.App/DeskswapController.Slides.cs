using System.Diagnostics;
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

    /// <summary>The indicators are left out of captures until the slide has captured the new desktop.</summary>
    private bool _indicatorsHiddenForSlide;

    /// <summary>What the last slide cost before its switch, for the log line written when it ends.</summary>
    private string? _slideCost;

    /// <summary>Where the time goes in the sliding switch under way, for <see cref="_slideCost"/>; null otherwise.</summary>
    private SwitchTiming? _switchTiming;

    /// <summary>How many monitors the switch under way covered, for <see cref="_slideCost"/>.</summary>
    private int _coveredMonitors;

    /// <summary>The windows whose show/hide fade is off for a slide, until it has captured the new desktop.</summary>
    private List<WindowId> _transitionsOff = [];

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
        slides.NewDesktopsCaptured += (_, _) =>
        {
            if (!slides.AwaitsNewDesktopCapture)
            {
                ShowIndicatorsToCaptures();
                TurnTransitionsBackOn();
            }
        };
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

        ShowIndicatorsToCaptures();
        TurnTransitionsBackOn();
    }

    /// <summary>
    /// Right before a switch: the slides on monitors about to switch again the same way carry on (a shortcut pressed
    /// repeatedly or held, design §6.2), so the movement continues instead of starting over; every other slide is
    /// taken off the screen at once.
    /// </summary>
    /// <returns>The monitor areas whose slide carries on: they get no new cover.</returns>
    private HashSet<ScreenRect> CarryOnSlides(List<DesktopSlide> slides)
    {
        if (_slideAnimator is null)
        {
            return [];
        }

        var next = new List<SlideContinuation>();
        foreach (var slide in slides)
        {
            if (slide.SwapsWith is null && SlideArea(slide.Monitor) is { } area)
            {
                next.Add(new SlideContinuation(area, slide.Direction)); // A slide over another area starts over.
            }
        }

        try
        {
            var (carriedOn, removed) = _slideAnimator.ContinueOrFinish(next);
            if (removed)
            {
                _coverRemovedAt = Stopwatch.GetTimestamp();
            }

            if (carriedOn.Count == 0)
            {
                // Otherwise both wait for the slide's next capture (NewDesktopsCaptured).
                ShowIndicatorsToCaptures();
                TurnTransitionsBackOn();
            }

            return [.. carriedOn];
        }
        catch (ObjectDisposedException)
        {
            return []; // Shutting down: its thread took the covers away.
        }
    }

    /// <summary>
    /// Turns off Windows' own fade for the windows a sliding switch hides and shows: the slide captures the new desktop
    /// moments after the switch, which would otherwise catch the old windows fading out over the new ones fading in.
    /// </summary>
    private void TurnOffTransitionsForSlide(PoolChanges changes)
    {
        if (_slideAnimator?.AwaitsNewDesktopCapture != true)
        {
            return;
        }

        foreach (var window in changes.Hide.Concat(changes.Show))
        {
            if (WindowOperations.SetTransitionsDisabled(window, disabled: true))
            {
                _transitionsOff.Add(window);
            }
        }
    }

    /// <summary>Turns Windows' own fade back on once the switch has landed (or the slide was cut short).</summary>
    private void TurnTransitionsBackOn()
    {
        if (_transitionsOff.Count == 0)
        {
            return;
        }

        var windows = _transitionsOff;
        _transitionsOff = [];
        foreach (var window in windows)
        {
            WindowOperations.SetTransitionsDisabled(window, disabled: false);
        }
    }

    /// <summary>
    /// Leaves the indicators out of captures while a slide captures its new desktop, so they don't slide in with it
    /// (they stay above the slide, where they are).
    /// </summary>
    private void HideIndicatorsFromSlideCapture()
    {
        if (_slideAnimator?.AwaitsNewDesktopCapture == true && _indicators.SetHiddenFromCapture(true))
        {
            _indicatorsHiddenForSlide = true;
        }
    }

    private void ShowIndicatorsToCaptures()
    {
        if (_indicatorsHiddenForSlide)
        {
            _indicatorsHiddenForSlide = false;
            _indicators.SetHiddenFromCapture(false);
        }
    }

    /// <summary>
    /// The monitors that slide for a change: those whose desktop changed, unless the animation is off or the overview is
    /// open. Desktops with a full-screen window (a game or video) slide like any other (design §6.2).
    /// </summary>
    private List<DesktopSlide> PlanSlides(IReadOnlyList<DesktopInfo>? before)
    {
        if (before is null || IsOverviewOpen || IsPaused || _displaysSettling)
        {
            return [];
        }

        var slides = DesktopSlides.Plan(before, _pool.GetDesktops(), _settings.SlideAnimation);
        return [.. slides.Where(s => _layout.TryGet(s.Monitor, out _))];
    }

    /// <summary>
    /// The part of a monitor its slide covers: all of it, taskbar included. The taskbar's buttons differ from desktop
    /// to desktop, and with the whole monitor there is nothing to work out about where the taskbar is, how big, whether
    /// it hides itself, or whether a full-screen window hides it (design §6.2).
    /// </summary>
    /// <returns>The area; <see langword="null"/> if the monitor is gone.</returns>
    private ScreenRect? SlideArea(MonitorId monitor) => _layout.TryGet(monitor, out var display) ? display.Bounds : null;

    /// <summary>
    /// The covers a switch's slides need, in the order they stack (later ones on top): a swap's desktop arriving under
    /// the mouse, where the shortcut acted, crosses in front.
    /// </summary>
    private List<PlannedCover> PlanCovers(List<DesktopSlide> slides)
    {
        var planned = new List<PlannedCover>();
        foreach (var slide in slides)
        {
            if (SlideArea(slide.Monitor) is { } area)
            {
                // In a swap the desktop travels to the other monitor, if that one is covered too.
                var travelTo = slide.SwapsWith is { } other && slides.Exists(s => s.Monitor == other) ? SlideArea(other) : null;
                planned.Add(new PlannedCover(slide.Monitor, area, slide.Direction, travelTo));
            }
        }

        var acting = _layout.MonitorUnderCursor()?.Bounds;
        return [.. planned.OrderBy(p => p.TravelTo is { } to && to == acting)];
    }

    /// <summary>
    /// Covers each sliding monitor with its full-size picture, right before the switch, so the switch
    /// happens underneath. The covers take their own references to the pictures.
    /// </summary>
    /// <param name="covers">The pictures, in the order they stack.</param>
    /// <param name="prepared">Whether covers were prepared for this switch (they are removed if none is used).</param>
    private void CoverForSlides(List<SlideCover> covers, bool prepared)
    {
        _coveredMonitors = 0;
        if (covers.Count == 0)
        {
            if (prepared)
            {
                _slideAnimator?.Cover(covers); // Takes away the covers prepared for pictures that couldn't be taken.
            }

            return;
        }

        try
        {
            if (_switchTiming is { } timing)
            {
                timing.Captured = Stopwatch.GetTimestamp();
            }

            _coveredMonitors = Slides.Cover(covers);
            _indicators.BringToTop(); // A pill already on screen stays above the slide.
            if (_switchTiming is { } covered)
            {
                covered.Covered = Stopwatch.GetTimestamp();
                covered.Covers = Slides.LastCoverCost;
            }
        }
#pragma warning disable CA1031 // The slide is cosmetic: whatever went wrong, the switch goes on without it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Error("Could not start the slide animation; switching without it.", ex);
            _coveredMonitors = 0;
            FinishSlides();
        }
    }

    /// <summary>Notes that the switch was applied, and keeps what the slide cost before it for its log line.</summary>
    private void NoteSwitchApplied()
    {
        if (_coveredMonitors > 0)
        {
            if (_switchTiming is { } timing)
            {
                timing.Applied = Stopwatch.GetTimestamp();
                _slideCost = timing.Format(_coveredMonitors);
            }
            else
            {
                _slideCost = null;
            }
        }

        _coveredMonitors = 0;
    }

    /// <summary>Starts the slides, right after the switch.</summary>
    private void StartSlides(PoolChanges changes)
    {
        if (_slideAnimator?.IsActive == true)
        {
            _slideAnimator.Start(changes.Hide, changes.Show);
        }
    }

    /// <summary>A cover a switch's slide needs, planned before its picture is taken.</summary>
    /// <param name="Monitor">The monitor.</param>
    /// <param name="Area">The area it covers, and its picture's.</param>
    /// <param name="Direction">Which way it slides.</param>
    /// <param name="TravelTo">In a swap, the area of the monitor it travels to.</param>
    private sealed record PlannedCover(MonitorId Monitor, ScreenRect Area, SlideDirection Direction, ScreenRect? TravelTo);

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

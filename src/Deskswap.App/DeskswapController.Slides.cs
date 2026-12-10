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
    /// <param name="reason">What ends them, for the log.</param>
    private void FinishSlides(string reason)
    {
        try
        {
            if (_slideAnimator?.FinishAll(reason) == true)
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
    /// <param name="slides">The monitors that slide for the switch about to happen.</param>
    /// <param name="wholeScreen">Where a full-screen window is leaving or arriving.</param>
    /// <param name="reason">What the switch is, for the log of a slide it ends.</param>
    /// <returns>The work areas whose slide carries on: they get no new cover.</returns>
    private HashSet<ScreenRect> CarryOnSlides(List<DesktopSlide> slides, FullScreenSwitch wholeScreen, string reason)
    {
        if (_slideAnimator is null)
        {
            return [];
        }

        var next = new List<SlideContinuation>();
        foreach (var slide in slides)
        {
            if (slide.SwapsWith is null && SlideArea(slide.Monitor, wholeScreen) is { } area)
            {
                next.Add(new SlideContinuation(area, slide.Direction)); // A slide over another area starts over.
            }
        }

        try
        {
            var (carriedOn, removed) = _slideAnimator.ContinueOrFinish(next, reason);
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

        // Their dialogs too: they leave and come back with them (design §7).
        var windows = changes.Hide.Concat(changes.Show).ToList();
        foreach (var window in windows.Concat(_applier.OwnedWindowsOf(windows)))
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
    /// The part of a monitor its slide covers: the work area, so the taskbar stays put; or the whole monitor when a
    /// full-screen window in front (hiding the taskbar) is leaving or arriving there, so it slides whole.
    /// </summary>
    /// <returns>The area; <see langword="null"/> if the monitor is gone.</returns>
    private ScreenRect? SlideArea(MonitorId monitor, FullScreenSwitch wholeScreen) =>
        _layout.TryGet(monitor, out var display) ? wholeScreen.Covers(monitor) ? display.Bounds : display.WorkArea : null;

    /// <summary>
    /// The area a slide captures its new desktop from, when it isn't the slide's own: leaving a full-screen game for
    /// a desktop without one, the taskbar comes back with an animation of its own, so it is left out of the new
    /// desktop's picture and shows up in place rather than half-drawn in a moving picture. Only with the taskbar at
    /// the top or bottom, where the work area is as wide as the monitor and the row of pictures lines up.
    /// </summary>
    private ScreenRect? IncomingSlideArea(MonitorId monitor, FullScreenSwitch wholeScreen) =>
        wholeScreen.Leaving.Contains(monitor) && !wholeScreen.Arriving.Contains(monitor) && _layout.TryGet(monitor, out var display)
            && display.WorkArea.Left == display.Bounds.Left && display.WorkArea.Right == display.Bounds.Right
            ? display.WorkArea
            : null;

    /// <summary>
    /// The monitors where a full-screen window (a game, video or browser in F11) in front is leaving or arriving. Only
    /// a full-screen window in front hides the taskbar: one behind other windows leaves it showing, and the normal slide
    /// fits. Wherever the taskbar is (any edge, any size, hiding itself), the work area leaves it out.
    /// </summary>
    private FullScreenSwitch FullScreenMonitors(PoolChanges changes)
    {
        var leaving = new HashSet<MonitorId>();
        var arriving = new HashSet<MonitorId>();

        // Leaving: the window in use, if this switch hides it; or, on any monitor the switch hides windows on, one
        // in front of the taskbar that hides it (it needn't be the window in use).
        nint foreground = WindowInspector.ForegroundWindow;
        if (changes.Hide.Any(w => (nint)w.Handle == foreground) && IsFullScreen(foreground) is { } monitor)
        {
            leaving.Add(monitor);
        }

        foreach (var hiding in changes.Hide.Select(w => _layout.MonitorOf((nint)w.Handle)).OfType<DisplayMonitor>().DistinctBy(m => m.Id))
        {
            if (!leaving.Contains(hiding.Id) && WindowInspector.IsTaskbarCovered(hiding.Bounds) == true)
            {
                leaving.Add(hiding.Id);
            }
        }

        // Arriving: the window the switch brings to the front, and focuses, on the monitor it acts on.
        if (changes.Focus is { } focus)
        {
            var landing = changes.Show.Where(w => (changes.Relocations.FirstOrDefault(r => r.Window == w)?.To
                ?? _layout.MonitorOf((nint)w.Handle)?.Id) == focus.Monitor);
            var front = _applier.StackingOrder(landing).LastOrDefault(w => !WindowInspector.IsMinimized((nint)w.Handle));
            if (front != default && IsFullScreen((nint)front.Handle) is not null)
            {
                arriving.Add(focus.Monitor);
            }
        }

        return new FullScreenSwitch(leaving, arriving);

        MonitorId? IsFullScreen(nint window) =>
            _layout.MonitorOf(window) is { } monitor && WindowInspector.IsFullScreen(window, monitor.Bounds) ? monitor.Id : null;
    }

    /// <summary>
    /// The covers a switch's slides need, in the order they stack (later ones on top): a swap's desktop arriving under
    /// the mouse, where the shortcut acted, crosses in front.
    /// </summary>
    private List<PlannedCover> PlanCovers(List<DesktopSlide> slides, FullScreenSwitch wholeScreen)
    {
        var planned = new List<PlannedCover>();
        foreach (var slide in slides)
        {
            // The work area, so the taskbar stays where it is while the desktop slides (unless a game covers it).
            if (SlideArea(slide.Monitor, wholeScreen) is { } area)
            {
                // In a swap the desktop travels to the other monitor, if that one is covered too.
                var travelTo = slide.SwapsWith is { } other && slides.Exists(s => s.Monitor == other) ? SlideArea(other, wholeScreen) : null;
                planned.Add(new PlannedCover(slide.Monitor, area, slide.Direction, travelTo, IncomingSlideArea(slide.Monitor, wholeScreen)));
            }
        }

        var acting = _layout.MonitorUnderCursor()?.WorkArea;
        return [.. planned.OrderBy(p => p.TravelTo is { } to && to == acting)];
    }

    /// <summary>
    /// Covers each sliding monitor's work area with its full-size picture, right before the switch, so the switch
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
            FinishSlides("an error");
        }
    }

    /// <summary>
    /// Notes that the switch was applied: keeps what the slide cost before it for its log line, or, when no new slide
    /// covered it (the animation is off, or a slide carried on), logs where the time went right away (design §12).
    /// </summary>
    private void NoteSwitchApplied(PoolChanges changes)
    {
        if (_coveredMonitors > 0)
        {
            _slideCost = _switchTiming?.Format(_coveredMonitors);
        }
        else if (_switchTiming is { } timing && (changes.Hide.Count > 0 || changes.Show.Count > 0))
        {
            Log.Info(timing.FormatUncovered(carriedOn: _slideAnimator?.IsActive == true));
        }

        _coveredMonitors = 0;
    }

    /// <summary>
    /// What a change that ends the slides on screen is, for their log line: whether a slide was cut short by the next
    /// switch, or by windows changing while it ran (an app showing or hiding its own window, design §5.4).
    /// </summary>
    private static string DescribeForSlide(PoolChanges changes, bool slides)
    {
        if (slides)
        {
            return "the next switch";
        }

        if (changes.ActivatedBy is { } activated)
        {
            return $"a switch to the desktop of {Titles([activated])} (it showed itself)";
        }

        var parts = new List<string>();
        if (changes.Hide.Count > 0)
        {
            parts.Add($"hiding {Titles(changes.Hide)}");
        }

        if (changes.Show.Count > 0)
        {
            parts.Add($"showing {Titles(changes.Show)}");
        }

        if (changes.Relocations.Count > 0)
        {
            parts.Add($"moving {Titles(changes.Relocations.Select(r => r.Window))}");
        }

        if (changes.Focus is not null)
        {
            parts.Add("focusing a desktop");
        }

        if (changes.Indicators.Count > 0)
        {
            parts.Add("an indicator");
        }

        return parts.Count == 0 ? "a change" : string.Join(", ", parts);
    }

    /// <summary>Starts the slides, right after the switch.</summary>
    private void StartSlides(PoolChanges changes)
    {
        if (_slideAnimator?.IsActive == true)
        {
            // Pictures cut from the screen when their desktop was hidden (or since): what each window looked like drawn.
            var drawnBefore = new Dictionary<WindowId, WindowDetail>();
            foreach (var window in changes.Show)
            {
                if (_windowImages.TryGetValue(window, out var picture))
                {
                    drawnBefore[window] = picture.Detail();
                }
            }

            _slideAnimator.Start(changes.Hide, changes.Show, drawnBefore);
        }
    }

    /// <summary>A cover a switch's slide needs, planned before its picture is taken.</summary>
    /// <param name="Monitor">The monitor.</param>
    /// <param name="Area">The area it covers, and its picture's.</param>
    /// <param name="Direction">Which way it slides.</param>
    /// <param name="TravelTo">In a swap, the area of the monitor it travels to.</param>
    /// <param name="IncomingArea">The area to capture the new desktop from, when it isn't <paramref name="Area"/>.</param>
    private sealed record PlannedCover(MonitorId Monitor, ScreenRect Area, SlideDirection Direction, ScreenRect? TravelTo, ScreenRect? IncomingArea);

    /// <summary>The monitors a full-screen window in front is leaving, and those one is arriving on.</summary>
    /// <param name="Leaving">Monitors whose full-screen window in use the switch hides.</param>
    /// <param name="Arriving">Monitors where the switch brings a full-screen window to the front.</param>
    private sealed record FullScreenSwitch(HashSet<MonitorId> Leaving, HashSet<MonitorId> Arriving)
    {
        /// <summary>No full-screen window involved.</summary>
        public static readonly FullScreenSwitch None = new([], []);

        /// <summary>Gets a value indicating whether a monitor's slide covers the whole monitor.</summary>
        public bool Covers(MonitorId monitor) => Leaving.Contains(monitor) || Arriving.Contains(monitor);
    }

    /// <summary>
    /// Window pictures for the overview's desktop cards still to be cut out of a full-size picture: their
    /// frames were read before the switch hid them; the cutting waits until the switch is done.
    /// </summary>
    /// <param name="Image">The full-size picture (this holds its own reference).</param>
    /// <param name="Frames">Each window's frame, on screen, before it was hidden.</param>
    private sealed record PendingPictures(ScreenImage Image, List<(WindowId Window, ScreenRect Frame)> Frames);

    /// <summary>Cuts the windows' card-sized pictures out of the full-size pictures.</summary>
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

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Slide;

namespace Deskswap.Ui.Overview;

/// <summary>
/// The overview's motions when its desktop changes (overview-ux.md §7, §9): zooming into a chosen desktop, and the window
/// area's cross-slide when the desktop changes while it stays open.
/// </summary>
internal sealed partial class MonitorOverview
{
    /// <summary>
    /// What the zoom draws with WPF: the sharp wallpaper fading in where it is, and the chosen desktop's windows' card pictures
    /// standing in until their live previews have painted. Above everything but the taskbar's picture while it zooms;
    /// live previews are drawn above it all by the compositor.
    /// </summary>
    private readonly Canvas _zoomLayer = new() { IsHitTestVisible = false };

    /// <summary>The current desktop's tiles sliding out of the window area (cross-slide), until they are gone.</summary>
    private readonly List<LeavingTile> _leaving = [];

    private ZoomInto? _zoom;

    /// <summary>The wait before tiles that arrived with a cross-slide show their live previews.</summary>
    private PaintGate? _revealGate;

    /// <summary>What the last cross-slide's wait for its windows to draw came to, for its log line.</summary>
    private string _crossSlideDrawNote = string.Empty;

    /// <summary>Whether the windows a cross-slide brought have painted: each tile's live preview shows once it has arrived.</summary>
    private bool _revealReady;

    /// <summary>The frame times of the cross-slide's motion, while it moves.</summary>
    private FrameTiming? _crossSlideTiming;

    /// <summary>A cross-slide's frame times once it stopped moving, logged once the wait for its windows is over too.</summary>
    private FrameTiming? _crossSlideTimed;

    /// <summary>
    /// Puts each of these windows' last picture under its live preview, right before a switch hides them: once a window
    /// is hidden its preview is empty, and its tile then shows the picture rather than a blank frame while it leaves.
    /// </summary>
    /// <param name="hiding">
    /// The windows about to be hidden, or <see langword="null"/> for every window not minimized (a minimized window's
    /// preview is translucent, so a picture under it would show).
    /// </param>
    /// <returns>Whether a picture was added (it is on screen from the next frame drawn).</returns>
    public bool ShowPicturesUnder(IReadOnlySet<WindowId>? hiding)
    {
        if (_phase == Phase.Hidden)
        {
            return false;
        }

        bool added = false;
        foreach (var tile in _tiles.Values)
        {
            // A live tile's frame is empty under its preview: a child there is a picture already. Without a picture of
            // its own, its icon, as it shows once the preview is gone.
            if (tile.Thumbnail is not null && tile.Frame.Child is null
                && (hiding?.Contains(tile.Model.Id) ?? !tile.Model.IsMinimized))
            {
                tile.Frame.Child = Placeholder(tile);
                added = true;
            }
        }

        return added;
    }

    // ------------------------------------------------------------------ zoom into a chosen desktop

    /// <summary>
    /// Zooms into the desktop this monitor now shows, chosen in the overview, then hides (overview-ux.md §7, §9). The
    /// switch has already happened under the overview: the desktop's windows are really on screen, so they move as live
    /// previews from their spots in its card to their real places, while the wallpaper stays and sharpens and the
    /// strip and the old desktop's tiles leave. It ends exactly on the real desktop.
    /// </summary>
    /// <param name="after">The state after the switch.</param>
    /// <param name="desktop">The desktop this monitor now shows.</param>
    /// <param name="landing">What the switch hid and showed, to tell when its windows have painted.</param>
    /// <param name="switchedAt">When the switch was made, as a <see cref="Stopwatch"/> timestamp.</param>
    public void Zoom(OverviewState after, DesktopId desktop, SwitchLanding landing, long switchedAt)
    {
        if (_phase == Phase.Hidden)
        {
            return;
        }

        EndCrossSlide();
        _strip.CommitRename();
        bool fade = !SystemParameters.ClientAreaAnimation;
        double s = _scale;
        if (after.Monitors.FirstOrDefault(m => m.Id == Monitor.Id) is { } monitor)
        {
            Monitor = monitor;
        }

        // The card as it is drawn now (magnified, scrolled, grown on hover), in this window's pixels.
        var placement = _strip.CardPlacement(desktop, _root);
        var dips = placement?.Frame ?? CardFrame.Around(Monitor.Bounds.Width / s / 2, DesktopStrip.CollapsedHeight / 2, 160, Monitor.Bounds.Width, Monitor.Bounds.Height);
        var card = new CardFrame(Scale(dips.Card, s), dips.OriginX * s, dips.OriginY * s, dips.Scale * s);
        var inCard = placement?.Desktop.Windows.ToDictionary(w => w.Id) ?? [];
        var full = new MotionRect(0, 0, Monitor.Bounds.Width, Monitor.Bounds.Height);

        // Windows that end up on this monitor, bottom-most first: the chosen desktop's (from its card) and pinned ones
        // (from their tiles, as in Close). Minimized windows stay minimized.
        var ending = after.Windows.Where(w => w.Monitor == Monitor.Id && w.IsOnScreen && !w.IsMinimized).ToList();
        // Their card pictures say what each looked like drawn: a live preview waits until its window no longer looks
        // undrawn (design §6.2), the card picture standing in meanwhile.
        var drawnBefore = ending
            .Where(w => !(w.IsPinned && _tiles.ContainsKey(w.Id)))
            .Select(w => (w.Id, Image: inCard.GetValueOrDefault(w.Id)?.Image ?? w.Image))
            .Where(w => w.Image is not null)
            .Select(w => (w.Id, w.Image!.Detail()))
            .ToList();
        var zoom = new ZoomInto(fade, new PaintGate(landing, switchedAt, drawnBefore), _screen.Opacity, Monitor.Wallpaper is not null);
        foreach (var tile in _tiles.Values)
        {
            TakeOver(tile, resume: false);
            tile.Animating = false;
            tile.Hover = false;
            if (tile.Thumbnail is { } thumbnail)
            {
                thumbnail.Dispose(); // Not moving (taken over above); hidden windows have nothing left to show.
                tile.Thumbnail = null;
            }

            if (tile.Model.IsPinned && ending.Exists(w => w.Id == tile.Model.Id))
            {
                tile.Layer.Opacity = 0; // Its live preview goes back to its place from here.
                continue;
            }

            tile.Revealed = true;
            UpdatePlaceholder(tile); // Its picture, or its icon.
            ShowDecorations(tile, fade: false);
            tile.Layer.IsHitTestVisible = false;
            zoom.Leaving.Add((tile, FromRect(tile.Current)));
        }

        // The wallpaper stays where it is and only sharpens: the real one, at full size, fades in over the blurred,
        // dimmed backdrop. (Growing it from the card flickered: a scaled image is resampled differently every frame.)
        var wallpaper = Images.WallpaperView(Monitor.Wallpaper, _theme.Backdrop);
        wallpaper.Width = full.Width / s;
        wallpaper.Height = full.Height / s;
        wallpaper.Opacity = 0;
        _zoomLayer.Children.Add(wallpaper);
        zoom.Wallpaper = wallpaper;

        // The real desktop, icons and all, fades in over the wallpaper at the end (overview-ux.md §9). Registered before
        // the windows' previews, so the compositor draws it under them; above the taskbar's picture it would hide the
        // taskbar, so only the work area.
        if (!fade)
        {
            var work = Monitor.WorkArea;
            zoom.Desktop = WindowThumbnail.TryCreateForDesktop(_hwnd, work);
            zoom.DesktopRect = work.Offset(-Monitor.Bounds.Left, -Monitor.Bounds.Top);
            zoom.Desktop?.Update(zoom.DesktopRect, 0, visible: false);
        }

        foreach (var window in ending)
        {
            var real = MotionRect.From(window.Bounds.Offset(-Monitor.Bounds.Left, -Monitor.Bounds.Top));
            bool pinned = window.IsPinned && _tiles.ContainsKey(window.Id);
            var from = fade ? real
                : pinned ? FromRect(_tiles[window.Id].Current)
                : inCard.TryGetValue(window.Id, out var drawn) ? card.Place(drawn.Bounds)
                : card.Place(window.Bounds.Offset(-Monitor.Bounds.Left, -Monitor.Bounds.Top));

            // Created bottom-most first, so the compositor stacks the previews as the windows are stacked.
            var item = new ZoomWindow(from, real, gated: !pinned) { Thumbnail = WindowThumbnail.TryCreate(_hwnd, window.Handle) };
            if (item.Thumbnail is { } thumbnail)
            {
                // A pinned window is on screen and painted: it shows at once. The others wait for their window to paint.
                thumbnail.Update(from.Round(), fade ? (byte)0 : (byte)255, visible: pinned);
            }

            if (!pinned)
            {
                // Its card picture stands in for it until its live preview has painted.
                item.StandIn = StandIn(inCard.GetValueOrDefault(window.Id)?.Image ?? window.Image, window.Icon, from, real);
                _zoomLayer.Children.Add(item.StandIn);
            }

            zoom.Windows.Add(item);
        }

        Panel.SetZIndex(_zoomLayer, 100);
        if (zoom.FadesTaskbar)
        {
            Panel.SetZIndex(_screen, 101); // The taskbar's picture comes back over the wallpaper, as on screen.
        }

        _zoom = zoom;
        _phase = Phase.Zooming;
        _phaseStart = 0; // Timed from the first frame drawn.
        _phaseTiming = new FrameTiming();
        _handedBack = 0;
        StepZoom(zoom, 0, Stopwatch.GetTimestamp()); // So the first frame drawn is the card exactly as it was.
        EnsureRendering();
    }

    /// <summary>Takes the zoom one frame along; ends it (hiding the overview) once everything has arrived.</summary>
    /// <returns><see langword="true"/> while it goes on.</returns>
    private bool AnimateZoom(long now)
    {
        if (_phase != Phase.Zooming || _zoom is not { } zoom)
        {
            return false;
        }

        if (_phaseStart == 0)
        {
            _phaseStart = now;
            foreach (var window in zoom.Windows.Where(w => !w.Gated))
            {
                StartPreview(zoom, window);
            }
        }

        double elapsed = Stopwatch.GetElapsedTime(_phaseStart, now).TotalMilliseconds;
        StepZoom(zoom, elapsed, now);

        double duration = zoom.Fade ? OverviewMotion.CrossfadeMs : OverviewMotion.ZoomMs;
        bool arrived = zoom.Gate is null && zoom.Windows.TrueForAll(w => w.Arrived) && (zoom.Desktop is null || zoom.DesktopShown);
        if (elapsed < Math.Max(duration, OverviewMotion.LeaveMs) || (!arrived && elapsed < duration + CloseGraceMs))
        {
            return true;
        }

        ReportPhaseTiming();
        FinishClose();
        return false;
    }

    /// <summary>Places everything the zoom draws with WPF for a moment of it, and hands painted previews to the motion thread.</summary>
    private void StepZoom(ZoomInto zoom, double elapsed, long now)
    {
        double s = _scale;
        double duration = zoom.Fade ? OverviewMotion.CrossfadeMs : OverviewMotion.ZoomMs;
        double t = OverviewMotion.Fraction(elapsed, duration);
        double eased = zoom.Fade ? 1 : OverviewMotion.Decelerate(t);

        // With animation effects off nothing moves: the chosen desktop fades in over the overview.
        _zoomLayer.Opacity = zoom.Fade ? t : 1;
        if (zoom.Wallpaper is { } wallpaper)
        {
            wallpaper.Opacity = eased;
        }

        if (_phaseStart != 0 && zoom.Gate is { } gate && gate.IsOpen(now)) // Checked once per frame drawn.
        {
            zoom.Gate = null;
            zoom.DrawNote = gate.DrawNote;
            foreach (var window in zoom.Windows.Where(w => w.Gated))
            {
                Reveal(zoom, window, elapsed);
            }
        }

        foreach (var window in zoom.Windows)
        {
            if (window.StandIn is not { } standIn)
            {
                continue;
            }

            if (window.RemoveStandInAt is { } at && now >= at)
            {
                _zoomLayer.Children.Remove(standIn); // Its live preview has been on screen for a frame.
                window.StandIn = null;
                continue;
            }

            var r = zoom.Fade ? window.To : OverviewMotion.ZoomStep(window.From, window.To, elapsed);
            ((MatrixTransform)standIn.RenderTransform).Matrix = new Matrix(
                r.Width / Math.Max(1, window.To.Width), 0, 0, r.Height / Math.Max(1, window.To.Height), r.X / s, r.Y / s);
        }

        StepDesktop(zoom, elapsed);

        // The old desktop's tiles sink and fade; the strip fades; the taskbar comes back.
        foreach (var (tile, from) in zoom.Leaving)
        {
            var (rect, opacity) = OverviewMotion.LeaveStep(from, elapsed, sink: !zoom.Fade);
            double k = rect.Width / Math.Max(1, from.Width);
            tile.Layer.RenderTransform = new ScaleTransform(k, k, (from.X + (from.Width / 2)) / s, (from.Y + (from.Height / 2)) / s);
            tile.Layer.Opacity = opacity;
        }

        double leave = 1 - OverviewMotion.Fraction(elapsed, OverviewMotion.LeaveMs);
        _strip.Opacity = leave;
        _empty.Opacity = leave;
        if (zoom.FadesTaskbar)
        {
            _screen.Opacity = zoom.TaskbarFrom + ((1 - zoom.TaskbarFrom) * (zoom.Fade ? t : eased));
        }
    }

    /// <summary>
    /// Fades the real desktop in over the zoom's last part, once no card picture stands in for a window any more: the
    /// compositor draws it above everything WPF draws, a picture included. If a window keeps its picture (its preview
    /// never had content), the desktop isn't shown and its icons appear as the overview goes, as before.
    /// </summary>
    private void StepDesktop(ZoomInto zoom, double elapsed)
    {
        if (zoom.Desktop is not { } desktop || _phaseStart == 0)
        {
            return;
        }

        if (zoom.DesktopFrom is not { } from)
        {
            if (zoom.Gate is null && zoom.Windows.Exists(w => w.StandIn is not null && w.RemoveStandInAt is null))
            {
                desktop.Dispose(); // A picture that stays to the end: the desktop would cover it.
                zoom.Desktop = null;
                return;
            }

            if (elapsed < OverviewMotion.ZoomMs - OverviewMotion.DesktopFadeMs || zoom.Windows.Exists(w => w.StandIn is not null))
            {
                return;
            }

            zoom.DesktopFrom = from = elapsed;
        }

        double f = OverviewMotion.Fraction(elapsed - from, OverviewMotion.DesktopFadeMs);
        desktop.Update(zoom.DesktopRect, (byte)Math.Round(255 * f), visible: true);
        zoom.DesktopShown = f >= 1;
    }

    /// <summary>
    /// Shows a window's live preview once it has painted: from where the zoom has brought it, carrying on along the same
    /// curve on the motion thread. A window that still shows nothing keeps its card picture.
    /// </summary>
    private void Reveal(ZoomInto zoom, ZoomWindow window, double elapsed)
    {
        if (window.Thumbnail is not { } thumbnail)
        {
            return;
        }

        thumbnail.Refresh(); // Its frame and content, now that it is on screen.
        if (!thumbnail.HasContent)
        {
            thumbnail.Dispose();
            window.Thumbnail = null;
            return;
        }

        var now = zoom.Fade ? window.To : OverviewMotion.ZoomStep(window.From, window.To, elapsed);
        double t = OverviewMotion.Fraction(elapsed, zoom.Fade ? OverviewMotion.CrossfadeMs : OverviewMotion.ZoomMs);
        thumbnail.Update(now.Round(), zoom.Fade ? (byte)Math.Round(255 * t) : (byte)255);
        StartPreview(zoom, window);
        window.RemoveStandInAt = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 60); // A frame later, so neither is missing.
    }

    /// <summary>Moves a zooming window's live preview on the motion thread, on the zoom's own clock.</summary>
    private void StartPreview(ZoomInto zoom, ZoomWindow window)
    {
        if (window.Thumbnail is not { } thumbnail)
        {
            window.Arrived = true;
            return;
        }

        window.Arrived = false;
        double duration = zoom.Fade ? OverviewMotion.CrossfadeMs : OverviewMotion.ZoomMs;
        _host.Animator.Start(
            thumbnail,
            ToRect(window.From),
            ToRect(window.To),
            duration,
            easeIn: false,
            255,
            () =>
            {
                if (_zoom == zoom)
                {
                    window.Arrived = true;
                }
            },
            startAt: _phaseStart,
            fadeIn: zoom.Fade);
    }

    /// <summary>A window's card picture (or its icon), drawn at its real size and scaled to where the zoom has it.</summary>
    private Border StandIn(PixelImage? picture, nint icon, MotionRect from, MotionRect to)
    {
        double s = _scale;
        var standIn = new Border
        {
            Width = to.Width / s,
            Height = to.Height / s,
            Background = _theme.Surface,
            ClipToBounds = true,
            RenderTransform = new MatrixTransform(),
        };
        if (picture is not null)
        {
            var image = new Image { Source = Images.ToBitmap(picture), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
            standIn.Child = image;
        }
        else if (Images.FromIcon(icon) is { } iconImage)
        {
            // As the card draws it, grown with the window.
            double size = Math.Min(20, Math.Min(from.Width, from.Height) / s * 0.6) * to.Width / Math.Max(1, from.Width);
            standIn.Child = new Image { Source = iconImage, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        return standIn;
    }

    /// <summary>Lets go of everything the zoom held (called as the overview hides).</summary>
    private void EndZoom()
    {
        if (_zoom is not { } zoom)
        {
            return;
        }

        _zoom = null;
        zoom.Desktop?.Dispose();
        zoom.Desktop = null;
        foreach (var window in zoom.Windows)
        {
            if (window.Thumbnail is { } thumbnail)
            {
                _host.Animator.Stop(thumbnail, out _, out _); // Before releasing it: the motion thread must not touch it after.
                thumbnail.Dispose();
                window.Thumbnail = null;
            }
        }

        foreach (var (tile, _) in zoom.Leaving)
        {
            tile.Layer.RenderTransform = null;
        }

        _zoomLayer.Children.Clear();
        _zoomLayer.Opacity = 1;
        Panel.SetZIndex(_zoomLayer, 0);
        Panel.SetZIndex(_screen, 0);
        _strip.Opacity = 0; // As a finished closing leaves it; the next opening fades it in.
        _empty.Opacity = 1;
    }

    // ------------------------------------------------------------------ cross-slide (overview stays open)

    /// <summary>Starts a cross-slide: tiles that arrive with it show their live previews once their windows have painted.</summary>
    /// <param name="slide">The cross-slide.</param>
    /// <param name="drawnBefore">Where the arriving windows' pictures held detail: their previews wait until none looks undrawn.</param>
    private void BeginCrossSlide(CrossSlide slide, IReadOnlyList<(WindowId Window, WindowDetail Before)> drawnBefore)
    {
        if ((_crossSlideTiming ?? _crossSlideTimed) is { } timing)
        {
            ReportCrossSlide(timing, cutShort: _crossSlideTiming is not null);
        }

        _revealGate = new PaintGate(slide.Landing, Stopwatch.GetTimestamp(), drawnBefore);
        _crossSlideDrawNote = string.Empty;
        _revealReady = false;
        _crossSlideTiming = new FrameTiming();
        EnsureRendering();
    }

    /// <summary>Slides a tile of the desktop being left out of the window area, the way the content moves.</summary>
    private void SlideOut(WindowId id, CrossSlide slide)
    {
        if (!_tiles.TryGetValue(id, out var tile))
        {
            return;
        }

        TakeOver(tile, resume: false);
        tile.Animating = false;
        if (tile.Thumbnail is { } thumbnail)
        {
            thumbnail.Dispose(); // Its window is hidden: the preview is empty from now on.
            tile.Thumbnail = null;
        }

        _tiles.Remove(id);
        _order.Remove(id);
        tile.Revealed = true;
        tile.RevealFading = false;
        tile.RevealOpacity = 1;
        UpdatePlaceholder(tile);
        ShowDecorations(tile, fade: false);
        ApplyDecorations(tile, tile.Current);
        tile.Layer.IsHitTestVisible = false;
        bool fade = !SystemParameters.ClientAreaAnimation;
        double offset = fade ? 0 : OverviewMotion.CrossSlideOffset(slide.Direction, Monitor.Bounds.Width, incoming: false);
        _leaving.Add(new LeavingTile(tile.Layer, offset, fade, DrawnSpan(tile.Layer)));
    }

    /// <summary>
    /// Where a tile's layer draws across the screen (shadow, ring and caption included), in this window's pixels: once
    /// all of it has slid past an edge, the tile is let go.
    /// </summary>
    private (double Left, double Right) DrawnSpan(Canvas layer)
    {
        // As last laid out: it was on screen where it is (no layout pass forced here, in the switch's path).
        var bounds = VisualTreeHelper.GetDescendantBounds(layer);
        if (bounds.IsEmpty)
        {
            return (0, Monitor.Bounds.Width); // Never laid out: taken as spanning the screen, so it goes when the slide ends.
        }

        bounds = layer.TransformToAncestor(_root).TransformBounds(bounds);
        return (bounds.Left * _scale, bounds.Right * _scale);
    }

    /// <summary>Takes the cross-slide's leaving tiles one frame along, and shows arrived previews once they have painted.</summary>
    /// <returns><see langword="true"/> while it goes on.</returns>
    private bool AnimateCrossSlide(long now)
    {
        bool busy = false;
        if (_revealGate is { } gate)
        {
            busy = true;

            // Its previews show only once their tiles are in place, so the watch for undrawn windows waits for the
            // motion to end: each of its rounds costs the screen a frame (PaintGate.IsOpen).
            if (gate.IsOpen(now, mayWatch: !IsCrossSliding()))
            {
                _revealGate = null;
                _revealReady = true;
                _crossSlideDrawNote = gate.DrawNote;
            }
        }

        if (_revealReady)
        {
            // Arriving tiles slide in as their pictures, all drawn by WPF, so frame, caption and picture move as one: a
            // live preview moved from the UI thread lands a frame before what WPF draws with it, and trailed it. Each
            // shows its live preview once it is in place.
            var waiting = _tiles.Values.Where(t => !t.Revealed).ToList();
            foreach (var tile in waiting.Where(t => !t.Animating && !t.Moving))
            {
                RevealTile(tile);
            }

            _revealReady = _tiles.Values.Any(t => !t.Revealed);
            busy |= _revealReady;
        }

        // Fades the motion thread doesn't run (see RevealTile): taken back from it mid-fade.
        foreach (var tile in _tiles.Values.Where(t => t.RevealFading && !t.FadingOnMotionThread).ToList())
        {
            if (tile.RevealStart == 0)
            {
                tile.RevealStart = now;
            }

            double f = OverviewMotion.Fraction(Stopwatch.GetElapsedTime(tile.RevealStart, now).TotalMilliseconds, OverviewMotion.PreviewFadeInMs);
            tile.RevealOpacity = OverviewMotion.Decelerate(f);
            if (f >= 1)
            {
                tile.RevealOpacity = 1;
                tile.RevealFading = false;
                UpdatePlaceholder(tile); // The picture goes a frame after the preview is opaque (WPF draws after the compositor).
            }

            if (!tile.Moving)
            {
                Apply(tile);
            }

            busy = true;
        }

        double s = _scale;
        for (int i = _leaving.Count - 1; i >= 0; i--)
        {
            var leaving = _leaving[i];
            if (leaving.Start == 0)
            {
                leaving.Start = now;
            }

            double elapsed = Stopwatch.GetElapsedTime(leaving.Start, now).TotalMilliseconds;
            double t = OverviewMotion.Fraction(elapsed, leaving.Fade ? OverviewMotion.CrossFadeOutMs : OverviewMotion.CrossSlideMs);
            bool gone = t >= 1;
            if (leaving.Fade)
            {
                leaving.Layer.Opacity = 1 - t;
            }
            else
            {
                double moved = leaving.Offset * OverviewMotion.Decelerate(t);
                leaving.Layer.RenderTransform = new TranslateTransform(moved / s, 0);

                // Past the edge it is nothing to draw: kept to the end, the slide to an empty desktop ran its last
                // 100–200 ms with nothing on screen moving, on frames that then come on WPF's idle timer (#35).
                gone |= OverviewMotion.HasLeftScreen(leaving.Span.Left, leaving.Span.Right, moved, Monitor.Bounds.Width);
            }

            if (gone)
            {
                _canvas.Children.Remove(leaving.Layer);
                _leaving.RemoveAt(i);
            }
        }

        busy |= _leaving.Count > 0;

        // Its frame times are those of the motion WPF draws: once that ends, frames with nothing for WPF to draw come on
        // a timer of about 60 Hz, not at the screen's rate, and the wait for the windows to draw is no motion. Previews
        // gliding on the motion thread (windows that stay) have their own line, and needn't keep this loop going.
        if (_crossSlideTiming is { } timing && !IsCrossSlidingInWpf())
        {
            _crossSlideTiming = null;
            _crossSlideTimed = timing;
        }

        if (_crossSlideTimed is { } timed && _revealGate is null)
        {
            ReportCrossSlide(timed, cutShort: false);
        }

        return busy;
    }

    /// <summary>Gets a value indicating whether anything of the cross-slide still moves: leaving or arriving tiles, gliding pinned ones.</summary>
    private bool IsCrossSliding() =>
        IsCrossSlidingInWpf() || _tiles.Values.Any(t => t.Moving && !t.FadingOnMotionThread);

    /// <summary>Gets a value indicating whether anything of the cross-slide that WPF draws still moves: leaving or arriving tiles.</summary>
    private bool IsCrossSlidingInWpf() => _leaving.Count > 0 || _tiles.Values.Any(t => t.Animating);

    /// <summary>Logs a cross-slide's frame times, with what the wait for its windows to draw came to.</summary>
    private void ReportCrossSlide(FrameTiming timing, bool cutShort)
    {
        if (timing.Frames > 1)
        {
            _host.Report(timing.Report($"Overview cross-slide on {Monitor.Label}, UI thread ({(cutShort ? "cut short" : $"{_tiles.Count} windows")})") + _crossSlideDrawNote);
        }

        _crossSlideTimed = null;
    }

    /// <summary>Shows a tile's live preview now that its window has painted; one that still shows nothing keeps its picture.</summary>
    private void RevealTile(Tile tile)
    {
        if (tile.Thumbnail is { } thumbnail)
        {
            thumbnail.Refresh();
            if (!thumbnail.HasContent)
            {
                thumbnail.Dispose();
                tile.Thumbnail = null;
            }
        }

        tile.Revealed = true;
        if (tile.Thumbnail is null || !SystemParameters.ClientAreaAnimation)
        {
            UpdatePlaceholder(tile);
            Apply(tile);
            return;
        }

        // Fades in over its picture, which goes once the preview is opaque. On the motion thread, one step per frame the
        // compositor draws: only the preview changes, and a frame with nothing for WPF to draw raises Rendering on a
        // timer of about 60 Hz, not at the screen's rate, so the fade stepped from Rendering ran at half the frame rate
        // of a 120 Hz screen, unevenly. Taken back mid-fade (TakeOver), the UI thread finishes it (AnimateCrossSlide).
        tile.RevealOpacity = 0;
        tile.RevealStart = 0;
        tile.RevealFading = true;
        Apply(tile);
        if (tile.Thumbnail is not { } preview || tile.Moving || tile.Animating)
        {
            return;
        }

        tile.Moving = true;
        tile.FadingOnMotionThread = true;
        int motion = ++tile.Motion;
        _host.Animator.Start(
            preview,
            tile.Current,
            tile.Current,
            OverviewMotion.PreviewFadeInMs,
            easeIn: false,
            FullOpacity(tile),
            () => OnRevealed(tile, motion),
            fadeIn: true,
            fadeCurve: OverviewMotion.Decelerate);
    }

    /// <summary>Called on the UI thread when a tile's live preview has faded in on the motion thread: its picture goes.</summary>
    private void OnRevealed(Tile tile, int motion)
    {
        if (!tile.Moving || tile.Motion != motion || !_tiles.TryGetValue(tile.Model.Id, out var current) || current != tile)
        {
            return; // Taken back (the UI thread finishes the fade), restarted or removed since.
        }

        tile.Moving = false;
        tile.FadingOnMotionThread = false;
        tile.RevealOpacity = 1;
        tile.RevealFading = false;
        UpdatePlaceholder(tile); // The preview is opaque on screen already: the compositor draws it before WPF's frame.
        Apply(tile);
    }

    /// <summary>Ends a cross-slide at once, as the overview zooms or hides: leaving tiles go.</summary>
    private void EndCrossSlide()
    {
        foreach (var leaving in _leaving)
        {
            _canvas.Children.Remove(leaving.Layer);
        }

        _leaving.Clear();
        _revealGate = null; // What still waits is a zoom's leaving tile or a closing overview's: nothing to reveal.
        _revealReady = false;
        _crossSlideTiming = null;
        _crossSlideTimed = null;
    }

    /// <summary>The last picture of a window, filling its tile (cropped from the top left, where title bars are).</summary>
    private static Border PictureView(PixelImage picture)
    {
        var image = new Image { Source = Images.ToBitmap(picture), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return new Border { Child = image, CornerRadius = new CornerRadius(7), ClipToBounds = true };
    }

    private static MotionRect FromRect(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    private static Rect ToRect(MotionRect r) => new(r.X, r.Y, r.Width, r.Height);

    private static MotionRect Scale(MotionRect r, double s) => new(r.X * s, r.Y * s, r.Width * s, r.Height * s);

    /// <summary>A switch that changed this monitor's desktop while the overview stays open.</summary>
    /// <param name="Direction">Which way the window area's content moves.</param>
    /// <param name="Landing">What the switch hid and showed.</param>
    internal sealed record CrossSlide(SlideDirection Direction, SwitchLanding Landing);

    /// <summary>A tile of the desktop being left, sliding out of the window area.</summary>
    private sealed class LeavingTile(Canvas layer, double offset, bool fade, (double Left, double Right) span)
    {
        public Canvas Layer { get; } = layer;

        /// <summary>Gets how far it travels, in pixels.</summary>
        public double Offset { get; } = offset;

        /// <summary>Gets a value indicating whether it fades in place instead (animation effects off).</summary>
        public bool Fade { get; } = fade;

        /// <summary>Gets where it draws across the screen before it moves, in pixels.</summary>
        public (double Left, double Right) Span { get; } = span;

        public long Start { get; set; }
    }

    /// <summary>A zoom into a chosen desktop, under way.</summary>
    private sealed class ZoomInto(bool fade, PaintGate gate, double taskbarFrom, bool fadesTaskbar)
    {
        /// <summary>Gets a value indicating whether it is the crossfade that replaces it with animation effects off.</summary>
        public bool Fade { get; } = fade;

        /// <summary>Gets or sets the wait for the shown windows to paint; <see langword="null"/> once it is over.</summary>
        public PaintGate? Gate { get; set; } = gate;

        /// <summary>Gets or sets what the wait for the windows to draw came to, for the log.</summary>
        public string DrawNote { get; set; } = string.Empty;

        public double TaskbarFrom { get; } = taskbarFrom;

        /// <summary>Gets a value indicating whether the taskbar's picture comes back (only that part of the screen image is kept).</summary>
        public bool FadesTaskbar { get; } = fadesTaskbar;

        public List<ZoomWindow> Windows { get; } = [];

        public List<(Tile Tile, MotionRect From)> Leaving { get; } = [];

        /// <summary>Gets or sets the sharp wallpaper fading in over the backdrop.</summary>
        public FrameworkElement? Wallpaper { get; set; }

        /// <summary>Gets or sets the live preview of the real desktop (wallpaper and icons) fading in at the end.</summary>
        public WindowThumbnail? Desktop { get; set; }

        /// <summary>Gets or sets where it is drawn: the work area, in this window's pixels.</summary>
        public ScreenRect DesktopRect { get; set; }

        /// <summary>Gets or sets when its fade started, in milliseconds into the zoom; <see langword="null"/> before.</summary>
        public double? DesktopFrom { get; set; }

        /// <summary>Gets or sets a value indicating whether it is fully shown.</summary>
        public bool DesktopShown { get; set; }
    }

    /// <summary>One window of the chosen desktop growing from its spot in the card to its real place.</summary>
    private sealed class ZoomWindow(MotionRect from, MotionRect to, bool gated)
    {
        /// <summary>Gets where it starts, in this window's pixels.</summary>
        public MotionRect From { get; } = from;

        /// <summary>Gets its real place.</summary>
        public MotionRect To { get; } = to;

        /// <summary>Gets a value indicating whether its preview waits for the switch to land and the window to paint.</summary>
        public bool Gated { get; } = gated;

        public WindowThumbnail? Thumbnail { get; set; }

        /// <summary>Gets or sets its card picture, shown until its live preview has painted.</summary>
        public Border? StandIn { get; set; }

        /// <summary>Gets or sets when to take the stand-in away (a frame after the preview showed).</summary>
        public long? RemoveStandInAt { get; set; }

        /// <summary>Gets or sets a value indicating whether its preview is in place (or it has none to wait for).</summary>
        public bool Arrived { get; set; } = true;
    }
}

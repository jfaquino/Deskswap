using System.Diagnostics;
using System.Globalization;
using System.Windows;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Overview;

namespace Deskswap.Ui.Slide;

/// <summary>A monitor's picture to slide away: what it showed right before it switched desktops.</summary>
/// <param name="Image">The picture, of the monitor's work area (the taskbar stays put).</param>
/// <param name="Direction">Which way it moves.</param>
/// <param name="TravelTo">
/// In a swap, the work area of the monitor this desktop goes to: the picture travels there instead of sliding.
/// </param>
/// <param name="IncomingArea">
/// The area to capture the new desktop from, when it isn't the picture's: leaving a full-screen game the old picture
/// is the whole monitor, but the new desktop's is the work area, so the taskbar comes back in place on its own.
/// </param>
public sealed record SlideCover(ScreenImage Image, SlideDirection Direction, ScreenRect? TravelTo = null, ScreenRect? IncomingArea = null);

/// <summary>What putting up the covers before a switch cost, for the log (design §12).</summary>
/// <param name="QueuedMs">How long the slide thread took to start on it, in ms.</param>
/// <param name="WorkMs">How long it took there to put the covers on screen, in ms.</param>
/// <param name="Prepared">How many covers were made ahead, while the pictures were taken (<see cref="SlideAnimator.Prepare"/>).</param>
/// <param name="Created">How many covers had to be made then.</param>
/// <param name="OnScreenMs">How long the caller then waited for the compositor to put them on screen, in ms.</param>
public readonly record struct CoverCost(double QueuedMs, double WorkMs, int Prepared, int Created, double OnScreenMs = 0);

/// <summary>A cover about to be needed, to get ready while its picture is taken.</summary>
/// <param name="Area">The area it will cover: the picture's.</param>
/// <param name="Travels">Whether its picture travels to another monitor (a swap) rather than sliding.</param>
public readonly record struct CoverPlan(ScreenRect Area, bool Travels);

/// <summary>A monitor about to switch again while it slides: its slide may carry on instead of starting over.</summary>
/// <param name="Area">The monitor's work area.</param>
/// <param name="Direction">Which way the new switch slides.</param>
public readonly record struct SlideContinuation(ScreenRect Area, SlideDirection Direction);

/// <summary>
/// The slide animation when a monitor switches desktops from a shortcut (design §6.2, overview-ux.md §7), as on macOS:
/// the old desktop slides out while the new one slides in beside it.
/// </summary>
/// <remarks>
/// <para>
/// Before the switch, each switching monitor is covered with its own picture (<see cref="Cover"/>), so the switch
/// happens underneath at full speed. The covers' windows are made while the pictures are taken (<see cref="Prepare"/>),
/// so covering only paints them. After it (<see cref="Start"/>), the new desktop is given a couple of frames to
/// paint, then captured from under the covers (they are left out of captures) and shown beside the old picture; both
/// then slide together. The caller turns off Windows' own fade of the windows it hides and shows for the switch, or the
/// capture would catch them half faded. Once in place, the new desktop's picture dissolves into the real desktop
/// (<see cref="SettleMs"/>), so an app that repainted meanwhile never pops. If the new desktop can't be captured, the
/// pictures slide off on their own, uncovering it. With Windows "Animation effects" off the old picture fades instead,
/// in half the time.
/// </para>
/// <para>
/// Each monitor's pictures form a row that scrolls. Switching again the same way while it slides
/// (<see cref="ContinueOrFinish"/>, a shortcut pressed repeatedly or held) doesn't start over: the next desktop is
/// captured and joins the end of the row, and the row carries on from where it is, at speed, to the new desktop. A
/// desktop passed before its picture was taken is skipped. Anything else ends the slide at once.
/// </para>
/// <para>
/// A swap looks different, so it is clear the two desktops changed places: both monitors go dark (a black backdrop)
/// and each desktop's picture travels across to the other monitor, the two crossing on the way, then dissolves into
/// the real desktop there. The pictures are the ones taken before the switch: nothing is captured after it.
/// </para>
/// <para>
/// It is purely cosmetic: it never takes focus or the mouse, never delays the switch, and <see cref="FinishAll"/>
/// removes it at once. The covers live on a thread of their own that moves them once per frame the compositor draws
/// (<c>DwmFlush</c>), like the overview's live previews (overview-ux.md §9), so work on the UI thread never makes them
/// stutter. Use the public members from the UI thread; events are raised there too.
/// </para>
/// </remarks>
public sealed class SlideAnimator : IDisposable
{
    /// <summary>How long the UI thread waits for the slide thread; past this, the slide is given up, never the switch.</summary>
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>A cover whose switch hasn't started by then is removed (e.g. the switch failed after covering).</summary>
    private const double MaxCoveredMs = 1000;

    /// <summary>
    /// How many frames the compositor gets to put the covers on screen before the switch goes on under them. A cover
    /// painted with GDI and made opaque reached the screen a few frames late, while the windows the switch hid vanished
    /// at once: the wallpaper showed in between in 33 of 44 switches made at once, 0 of 60 after three frames, which
    /// cost about 20 ms before every switch. A cover handed over in one <c>UpdateLayeredWindow</c> call
    /// (<see cref="ScreenCover"/>) is never on screen later than a hide asked for after it: 0 of 120 switches made at
    /// once, 60 on each of the owner's monitors (120 and 59.94 Hz), after the screen sat still 0.2 to 15 s
    /// (<c>tools/Deskswap.CaptureBench coverup</c>).
    /// </summary>
    private const int FramesToCover = 0;


    /// <summary>How long the new desktop's picture takes to dissolve into the real desktop once it is in place.</summary>
    private const double SettleMs = 100;

    /// <summary>
    /// The longest a carried-on slide waits for a picture of its new desktop: switching faster than the switches land
    /// (a held key) would otherwise keep restarting the wait, and the row would stand still until the key is let go.
    /// Counted from the first switch waiting at the next press (CaptureOverdue), and from its own switch while
    /// stepping, where it only cuts short the wait for painting (<see cref="PaintWait.MaxAwaitingMs"/>).
    /// </summary>
    private const double MaxAwaitingMs = PaintWait.MaxAwaitingMs;

    /// <summary>
    /// The longest a slide being replaced (a shortcut the other way) waits for its own switch to land before the screen
    /// under it is captured; within <see cref="CommandTimeout"/>, so the UI thread never gives up on it.
    /// </summary>
    private const double MaxRetiringLandingMs = 100;

    /// <summary>A slide being replaced whose replacement never covered it by then is removed anyway.</summary>
    private const double MaxRetiringMs = 250;

    /// <summary>
    /// A row's moves that take longer than this in one frame were held up (they normally take well under a
    /// millisecond): the compositor may have drawn a frame in the middle of them. Logged.
    /// </summary>
    private const double SlowMovesMs = 2;

    private readonly Lock _gate = new();
    private readonly Queue<Command> _commands = [];
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly SynchronizationContext? _ui;
    private readonly List<Active> _active = []; // Slide thread only.
    private readonly List<(CoverPlan Plan, ScreenCover Cover, long PreparedAt)> _prepared = []; // Slide thread only.
    private readonly List<(ScreenRect Area, ScreenCover Backdrop, long PreparedAt)> _preparedBackdrops = []; // Slide thread only.
    private readonly List<(Active Slide, long RetiredAt)> _retiring = []; // Slide thread only.
    private FrameTiming _timing = new(); // Slide thread only.
    private string? _captureNote; // Slide thread only.
    private int _carriedOn; // Slide thread only: switches that carried a slide on, for the log.
    private string? _cutShortBy; // Slide thread only: what ended the slides early, for the log.
    private double _slowestMovesMs; // Slide thread only: the longest a row's moves took in one frame, for the log.
    private int _slowMoves; // Slide thread only: frames whose moves took over SlowMovesMs, for the log.
    private Thread? _thread;
    private volatile int _onScreen;
    private volatile int _preparedCount;
    private volatile int _retiringCount;
    private int _preparing;
    private volatile bool _awaitingCapture;
    private volatile bool _stopping;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="SlideAnimator"/> class.</summary>
    /// <param name="ui">The UI thread's context, where events are raised.</param>
    public SlideAnimator(SynchronizationContext? ui) => _ui = ui;

    /// <summary>Raised after each animation with how smoothly it ran (frame times), for the log.</summary>
    public event EventHandler<string>? Measured;

    /// <summary>
    /// Raised once the new desktops have been captured from under the covers (or that was given up): Deskswap's other
    /// windows left out of captures for it can be seen by captures again, and the switch has landed.
    /// </summary>
    public event EventHandler? NewDesktopsCaptured;

    /// <summary>Raised if the slide thread failed; its covers are gone by then.</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>Gets a value indicating whether a cover is on screen.</summary>
    public bool IsActive => _onScreen > 0;

    /// <summary>
    /// Gets a value indicating whether a slide still has to capture its new desktop: until then, Deskswap's windows on
    /// screen must be left out of captures (<see cref="NewDesktopsCaptured"/> says when that is over).
    /// </summary>
    public bool AwaitsNewDesktopCapture => _awaitingCapture;

    /// <summary>Gets what the last <see cref="Cover"/> cost.</summary>
    public CoverCost LastCoverCost { get; private set; }

    /// <summary>Gets a value indicating whether the slides use the new desktop's picture, which is captured after the switch.</summary>
    public static bool CapturesNewDesktop => SystemParameters.ClientAreaAnimation;

    /// <summary>
    /// Covers each monitor with its picture, now, above every normal window. Returns once they are on screen, so the
    /// switch that follows happens underneath them.
    /// </summary>
    /// <param name="covers">The pictures; each cover takes its own reference to its picture.</param>
    /// <returns>How many covers are on screen.</returns>
    public int Cover(IReadOnlyList<SlideCover> covers)
    {
        ArgumentNullException.ThrowIfNull(covers);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (covers.Count == 0)
        {
            FinishPrepared();
            return 0;
        }

        bool fade = !CapturesNewDesktop; // Reduced motion (overview-ux.md §7, §8).
        int shown = 0;
        int prepared = 0;
        int created = 0;
        long asked = Stopwatch.GetTimestamp();
        long started = 0;
        long finished = 0;
        bool done = Run(() =>
        {
            long now = Stopwatch.GetTimestamp();
            started = now;
            var backdrops = new List<(ScreenRect Area, ScreenCover Backdrop, long PreparedAt)>(_preparedBackdrops);
            _preparedBackdrops.Clear(); // Kept, whatever happens to the prepared covers above them.
            CountPrepared();
            var travellers = new List<Active>();
            foreach (var request in covers)
            {
                var travelTo = fade ? null : request.TravelTo;

                // Left out of captures, so the new desktop can be captured from under it. Not changed later in the
                // slide: changing it can make the window blink. A swap's pictures capture nothing.
                bool hidden = !fade && travelTo is null;
                ScreenCover? cover = TakePrepared(new CoverPlan(request.Image.Source, travelTo is not null));
                if (cover is not null && cover.Show(request.Image))
                {
                    prepared++;
                }
                else
                {
                    // Made now, on top. So that the covers still stack in the order asked (a swap's stage goes under
                    // the first), the prepared ones that would have gone above it are dropped too.
                    cover?.Dispose();
                    DisposePrepared();
                    cover = ScreenCover.Show(request.Image, hiddenFromCapture: hidden);
                    created += cover is null ? 0 : 1;
                }

                if (cover is not null)
                {
                    var active = new Active(cover, request.Direction, fade, now)
                    {
                        TravelTo = travelTo,
                        IncomingArea = request.IncomingArea,
                        AwaitingCapture = hidden,
                        AwaitingSince = now,
                    };
                    _active.Add(active);
                    shown++;
                    if (travelTo is not null)
                    {
                        travellers.Add(active);
                    }
                }
            }

            // A swap's black stage, prepared under the pictures, goes up with them: made only once they start moving,
            // its window could reach the screen a frame or two late, and the windows the swap moved showed through.
            foreach (var active in travellers)
            {
                int index = backdrops.FindIndex(b => b.Area == active.Area);
                if (index >= 0 && backdrops[index].Backdrop.ShowAsBackdrop())
                {
                    active.Backdrop = backdrops[index].Backdrop;
                    backdrops.RemoveAt(index);
                }
            }

            foreach (var (_, backdrop, _) in backdrops)
            {
                backdrop.Dispose();
            }

            // A backdrop that couldn't be prepared goes up once the switch has started (Start), under the pictures. The
            // slides this switch replaces were kept until now, under the new covers, so the screen never shows the
            // desktop between the two; they go right after this returns (destroying their windows takes several
            // milliseconds the switch needn't wait for).
            DisposePrepared();
            if (_retiring.Count > 0)
            {
                Post(DisposeRetiring);
            }

            _onScreen = _active.Count;
            UpdateAwaitingCapture();
            finished = Stopwatch.GetTimestamp();
        });
        // Not on the slide thread: it moves pictures of slides still running meanwhile.
        long waited = Stopwatch.GetTimestamp();
        if (done && shown > 0)
        {
            for (int i = 0; i < FramesToCover; i++)
            {
                ScreenCapture.WaitForCompositor();
            }
        }

        LastCoverCost = started == 0 || finished == 0
            ? default
            : new CoverCost(
                Stopwatch.GetElapsedTime(asked, started).TotalMilliseconds,
                Stopwatch.GetElapsedTime(started, finished).TotalMilliseconds,
                prepared,
                created,
                Stopwatch.GetElapsedTime(waited).TotalMilliseconds);
        return done ? shown : 0;
    }

    /// <summary>
    /// Gets covers ready for the pictures about to be taken, on the slide thread while the UI thread captures the
    /// screen (design §12): each window is made and put in place, transparent, so <see cref="Cover"/> only has to paint
    /// it. Returns at once. Covers not used by the next <see cref="Cover"/> are removed then, or by
    /// <see cref="FinishAll"/>, or within a second.
    /// </summary>
    /// <param name="plans">The covers to come, in the order <see cref="Cover"/> will get them (later ones on top).</param>
    public void Prepare(IReadOnlyList<CoverPlan> plans)
    {
        ArgumentNullException.ThrowIfNull(plans);
        if (_disposed || plans.Count == 0)
        {
            return;
        }

        bool fade = !CapturesNewDesktop;
        Interlocked.Increment(ref _preparing);
        Post(() =>
        {
            try
            {
                DisposePrepared(); // Any left from a switch that never covered.
                long now = Stopwatch.GetTimestamp();

                // A swap's black stages first, so the pictures prepared next go above them.
                foreach (var plan in plans.Where(p => p.Travels && !fade))
                {
                    if (ScreenCover.PrepareBackdrop(plan.Area) is { } backdrop)
                    {
                        _preparedBackdrops.Add((plan.Area, backdrop, now));
                    }
                }

                foreach (var plan in plans)
                {
                    var travels = plan.Travels && !fade;
                    if (ScreenCover.Prepare(plan.Area, hiddenFromCapture: !fade && !travels) is { } cover)
                    {
                        _prepared.Add((plan with { Travels = travels }, cover, now));
                    }
                }

                CountPrepared();
            }
            finally
            {
                Interlocked.Decrement(ref _preparing);
            }
        });
    }

    /// <summary>
    /// Removes covers prepared for a switch that won't cover after all (none of its monitors slide), and the slides it
    /// was to replace.
    /// </summary>
    private void FinishPrepared()
    {
        if (Volatile.Read(ref _preparing) > 0 || _preparedCount > 0 || _retiringCount > 0)
        {
            Run(() =>
            {
                DisposePrepared();
                DisposeRetiring();
            });
        }
    }

    /// <summary>Takes the first prepared cover for a plan, if there is one. Slide thread only.</summary>
    private ScreenCover? TakePrepared(CoverPlan plan)
    {
        int index = _prepared.FindIndex(p => p.Plan == plan);
        if (index < 0)
        {
            return null;
        }

        var cover = _prepared[index].Cover;
        _prepared.RemoveAt(index);
        CountPrepared();
        return cover;
    }

    private void CountPrepared() => _preparedCount = _prepared.Count + _preparedBackdrops.Count;

    /// <summary>Removes the covers prepared and not used. Slide thread only.</summary>
    private void DisposePrepared()
    {
        foreach (var (_, cover, _) in _prepared)
        {
            cover.Dispose();
        }

        _prepared.Clear();
        foreach (var (_, backdrop, _) in _preparedBackdrops)
        {
            backdrop.Dispose();
        }

        _preparedBackdrops.Clear();
        _preparedCount = 0;
    }

    /// <summary>Removes the slides kept on screen until the switch replacing them covered. Slide thread only.</summary>
    private void DisposeRetiring()
    {
        foreach (var (slide, _) in _retiring)
        {
            slide.Dispose();
        }

        _retiring.Clear();
        _retiringCount = 0;
    }

    /// <summary>
    /// Right before a switch, while slides may be on screen: each slide on a monitor that is about to switch again the
    /// same way carries on (the switch's new desktop will join its row); every other slide stops where it is. One left
    /// out of captures stays on screen, once its own switch has landed, until the next <see cref="Cover"/> puts the new
    /// covers above it (so the desktop never shows between the two); any other is removed at once. Returns once that
    /// is done, so the switch happens under the slides that carry on.
    /// </summary>
    /// <param name="next">The monitors about to switch, and which way each slides.</param>
    /// <param name="reason">What ends the slides that don't carry on, for the log.</param>
    /// <returns>
    /// The work areas whose slide carries on: they need no new cover. <see cref="Start"/> is still to be called after
    /// the switch.
    /// </returns>
    public (IReadOnlySet<ScreenRect> CarriedOn, bool Removed) ContinueOrFinish(IReadOnlyList<SlideContinuation> next, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        var carriedOn = new HashSet<ScreenRect>();
        if (_disposed || !IsActive)
        {
            return (carriedOn, FinishAll(reason));
        }

        bool removed = false;
        Run(() =>
        {
            long now = Stopwatch.GetTimestamp();
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var active = _active[i];
                bool same = next.Contains(new SlideContinuation(active.Area, active.Direction))
                    || (active.IncomingArea is { } incomingArea && next.Contains(new SlideContinuation(incomingArea, active.Direction)));
                if (same)
                {
                    CaptureOverdue(active, now);
                }

                if (same && active.CarryOn(now))
                {
                    carriedOn.Add(active.Area);
                    _carriedOn++;
                }
                else if (!active.Fade && active.TravelTo is null)
                {
                    // Left out of captures: the screen under it can be captured while it stays, once its own switch
                    // has landed (or the capture would catch that switch's windows half hidden or shown).
                    removed = true;
                    WaitToLand(active, now);
                    _active.RemoveAt(i);
                    _retiring.Add((active, now));
                    _retiringCount = _retiring.Count;
                }
                else
                {
                    removed = true;
                    Remove(i);
                }
            }

            _onScreen = _active.Count;
            UpdateAwaitingCapture();
            if (_active.Count == 0)
            {
                _cutShortBy = reason;
                Report(cutShort: true);
            }
        });
        return (carriedOn, removed);
    }

    /// <summary>
    /// Waits, briefly, for a slide's switch to land, so the screen under it is no longer changing. Slide thread only.
    /// </summary>
    /// <returns><see langword="true"/> if it has landed, or was given up on (an app not responding).</returns>
    private static bool WaitToLand(Active active, long now)
    {
        if (active.StartedAt == 0 || active.LandedAt != 0 || active.Landing is not { } landing)
        {
            return active.StartedAt != 0;
        }

        while (true)
        {
            if (landing.HasLanded() || Stopwatch.GetElapsedTime(active.StartedAt).TotalMilliseconds >= PaintWait.MaxLandingMs)
            {
                active.LandedAt = Stopwatch.GetTimestamp();
                return true;
            }

            if (Stopwatch.GetElapsedTime(now).TotalMilliseconds >= MaxRetiringLandingMs)
            {
                return false;
            }

            ScreenCover.PumpMessages();
            Thread.Sleep(1);
        }
    }

    /// <summary>
    /// Right before another switch carries a slide on (a held key): if its new desktop's picture is overdue, takes it
    /// now, once that switch has landed and before the next one starts, so the row keeps moving with a true picture.
    /// Slide thread only.
    /// </summary>
    private void CaptureOverdue(Active active, long now)
    {
        if (active.AwaitingCapture && active.StartedAt != 0
            && Stopwatch.GetElapsedTime(active.AwaitingSince, now).TotalMilliseconds >= MaxAwaitingMs
            && WaitToLand(active, now))
        {
            CaptureNewDesktops([active], notify: false); // Carried on next, so it awaits a capture again at once.
        }
    }

    /// <summary>
    /// Starts the slides: call right after the switch. The new desktop is captured once the switch has landed: hiding
    /// and showing windows is asynchronous (each app does it when it gets to it), so until then the screen can still
    /// show windows of the old desktop, or windows of the new one not shown, moved or painted yet.
    /// </summary>
    /// <param name="hidden">The windows the switch hid.</param>
    /// <param name="shown">The windows the switch showed.</param>
    /// <param name="drawnBefore">
    /// Where the shown windows' pictures from before they were hidden held detail, for those that have one: the new
    /// desktop's picture is taken again while one of them looks undrawn in it.
    /// </param>
    public void Start(IReadOnlyList<WindowId> hidden, IReadOnlyList<WindowId> shown, IReadOnlyDictionary<WindowId, WindowDetail>? drawnBefore = null)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(shown);
        if (_disposed || !IsActive)
        {
            return;
        }

        var landing = new SwitchLanding([.. hidden], [.. shown]);
        WindowId[] shownWindows = [.. shown];
        var detail = drawnBefore is null ? new Dictionary<WindowId, WindowDetail>() : new Dictionary<WindowId, WindowDetail>(drawnBefore);
        Post(() =>
        {
            long now = Stopwatch.GetTimestamp();
            var starting = _active.Where(a => a.StartedAt == 0).ToList();
            foreach (var active in starting)
            {
                active.StartedAt = now;
                active.Shown = shownWindows;
                active.DrawnBefore = detail;
                active.Retakes = 0;
                active.Landing = active.Unlanded is { } before ? before.Then(landing) : landing;
                active.Unlanded = null;

                // The new desktop's cover, ready (transparent, under the old picture) while the switch lands. Only
                // while the row stands still: making a window can take longer than a frame.
                if (active.AwaitingCapture && active.MotionStart == 0 && active.To == active.Position)
                {
                    active.Incoming ??= ScreenCover.Prepare(active.IncomingArea ?? active.Area, below: active.Pictures[0], hiddenFromCapture: true);
                }
            }

            // A swap's black stage, below all its travelling pictures (the first one is the lowest): hidden under them
            // until they move, so it goes up now rather than before the switch.
            var travellers = starting.Where(a => a.TravelTo is not null && a.Backdrop is null).ToList();
            foreach (var active in travellers)
            {
                active.Backdrop = ScreenCover.ShowBackdrop(active.Area, below: travellers[0].Pictures[0]);
            }
        });
    }

    /// <summary>
    /// Removes the slides <see cref="ContinueOrFinish"/> kept on screen for a replacement, if <see cref="Cover"/>
    /// hasn't: call once the switch's covers are up, or once it is clear there are none. Returns at once; they go
    /// next on the slide thread.
    /// </summary>
    public void FinishReplaced()
    {
        if (!_disposed && _retiringCount > 0)
        {
            Post(DisposeRetiring);
        }
    }

    /// <summary>
    /// Removes every cover now, wherever its animation is (the overview opening, pause, an error, another kind of
    /// switch). Returns once they are gone.
    /// </summary>
    /// <param name="reason">What ends them, for the log.</param>
    /// <returns><see langword="true"/> if one was on screen (it may still be in the last frame drawn).</returns>
    public bool FinishAll(string? reason = null)
    {
        bool pending;
        lock (_gate)
        {
            pending = _commands.Count > 0;
        }

        if (_disposed || (!IsActive && !pending && _preparedCount == 0 && _retiringCount == 0 && Volatile.Read(ref _preparing) == 0))
        {
            return false;
        }

        bool any = false;
        Run(() =>
        {
            any = _active.Count > 0 || _retiring.Count > 0;
            _cutShortBy = reason;
            RemoveAll();
            DisposePrepared();
            DisposeRetiring();
        });
        return any;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopping = true;
        _wake.Set();
        _thread?.Join(CommandTimeout);
        _wake.Dispose();
    }

    /// <summary>Runs an action on the slide thread and waits for it, at most <see cref="CommandTimeout"/>.</summary>
    private bool Run(Action action)
    {
        using var command = new Command(action);
        Enqueue(command);
        return command.Done.Wait(CommandTimeout);
    }

    private void Post(Action action) => Enqueue(new Command(action));

    private void Enqueue(Command command)
    {
        lock (_gate)
        {
            _commands.Enqueue(command);
        }

        EnsureThread();
        _wake.Set();
    }

    private void EnsureThread()
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "Deskswap slide",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    private void Loop()
    {
        while (!_stopping)
        {
            try
            {
                RunCommands();
                ExpirePrepared();
                if (_active.Count == 0)
                {
                    _wake.WaitOne(
                        _retiring.Count > 0 ? TimeSpan.FromMilliseconds(MaxRetiringMs)
                        : _preparedCount > 0 ? TimeSpan.FromMilliseconds(MaxCoveredMs)
                        : Timeout.InfiniteTimeSpan);
                    continue;
                }

                ScreenCover.PumpMessages();
                long now = Stopwatch.GetTimestamp();
                var step = Step(now);
                _onScreen = _active.Count;
                if (step == StepResult.Moved)
                {
                    _timing.Frame(now);
                    _timing.Work(Stopwatch.GetTimestamp() - now);
                    if (_active.Count == 0)
                    {
                        Report(cutShort: false);
                    }
                }

                if (step == StepResult.Idle)
                {
                    _wake.WaitOne(4); // Covered, waiting for the switch to finish: keep handling window messages.
                }
                else
                {
                    ScreenCapture.WaitForCompositor(); // One step per composed frame.
                }
            }
#pragma warning disable CA1031 // Any failure must take the covers off the screen; an exception here would end the process.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                RemoveAll();
                DisposePrepared();
                DisposeRetiring();
                _ui?.Post(_ => Failed?.Invoke(this, ex), null);
            }
        }

        RemoveAll();
        DisposePrepared();
        DisposeRetiring();
    }

    /// <summary>
    /// Removes prepared covers whose switch never came (it failed, or covered nothing), and slides kept for a
    /// replacement that never covered.
    /// </summary>
    private void ExpirePrepared()
    {
        long preparedAt = _prepared.Count > 0 ? _prepared[0].PreparedAt
            : _preparedBackdrops.Count > 0 ? _preparedBackdrops[0].PreparedAt
            : 0;
        if (preparedAt != 0 && Stopwatch.GetElapsedTime(preparedAt).TotalMilliseconds >= MaxCoveredMs)
        {
            DisposePrepared();
        }

        if (_retiring.Count > 0 && Stopwatch.GetElapsedTime(_retiring[0].RetiredAt).TotalMilliseconds >= MaxRetiringMs)
        {
            DisposeRetiring();
        }
    }

    private void RunCommands()
    {
        while (true)
        {
            Command? command;
            lock (_gate)
            {
                if (!_commands.TryDequeue(out command))
                {
                    return;
                }
            }

            try
            {
                command.Action();
            }
            finally
            {
                command.Complete();
            }
        }
    }

    /// <summary>Takes each slide one frame along; removes those that are done.</summary>
    private StepResult Step(long now)
    {
        var result = StepResult.Idle;

        // Started slides wait for the switch to land and the new desktop to paint, then capture it, all monitors at once.
        var waiting = _active.Where(a => a.StartedAt != 0 && a.AwaitingCapture).ToList();
        if (waiting.Count > 0)
        {
            foreach (var active in waiting.Where(a => a.LandedAt == 0))
            {
                if (PaintWait.IsLanded(active.Landing, active.StartedAt, now))
                {
                    active.LandedAt = now;
                }
            }

            // Never before the switch has landed (or given up on an app): a picture taken earlier shows the old
            // desktop's windows, which then slide in and vanish. The wait for painting is cut short only once the
            // switch itself is that old: counted from the cover, a slow switch (100 ms and more) used it all up and
            // the new desktop was captured before its windows had drawn. A held key's overdue picture is taken at the
            // next press instead (CaptureOverdue).
            if (waiting.TrueForAll(a => PaintWait.HasPainted(a.StartedAt, a.LandedAt, a.FramesWaited, now))
                && CaptureNewDesktops(waiting, mayRetake: true))
            {
                // Capturing takes a frame or more: motion goes on from the next frame, timed from there.
                return StepResult.Waiting;
            }

            foreach (var active in waiting.Where(a => a.LandedAt != 0))
            {
                active.FramesWaited++;
            }

            result = StepResult.Waiting;
        }

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var active = _active[i];
            if (active.StartedAt == 0 && Stopwatch.GetElapsedTime(active.CoveredAt, now).TotalMilliseconds > MaxCoveredMs)
            {
                Remove(i); // Its switch never came.
                continue;
            }

            if (active.Fade)
            {
                if (active.StartedAt != 0)
                {
                    result = StepResult.Moved;
                    if (StepFade(active, now))
                    {
                        Remove(i);
                    }
                }

                continue;
            }

            if (active.TravelTo is { } target)
            {
                if (active.StartedAt != 0)
                {
                    result = StepResult.Moved;
                    if (StepTravel(active, target, now))
                    {
                        Remove(i);
                    }
                }

                continue;
            }

            if (active.MotionStart == 0 && active.To == active.Position)
            {
                continue; // Covered, waiting for its new desktop's picture.
            }

            result = StepResult.Moved;
            if (StepRow(active, now))
            {
                Remove(i);
            }
        }

        return result;
    }

    /// <summary>Moves a row of pictures one frame along; returns <see langword="true"/> when it is done.</summary>
    private bool StepRow(Active active, long now)
    {
        if (active.MotionStart == 0)
        {
            active.MotionStart = now; // Timed from its first frame, so a late start never skips ahead.
        }

        double elapsed = Stopwatch.GetElapsedTime(active.MotionStart, now).TotalMilliseconds;
        if (elapsed < DesktopSlides.DurationMs)
        {
            double progress = DesktopSlides.Progress(elapsed, DesktopSlides.DurationMs, active.Glides);
            active.Position = active.From + (progress * (active.To - active.From));
            NoteMoves(active.PlaceRow());
            return false;
        }

        active.Position = active.To;
        if (active.Uncovering)
        {
            return true; // Slid off: the real desktop is there.
        }

        NoteMoves(active.PlaceRow());
        if (active.AwaitingCapture)
        {
            return false; // In place; the next desktop is on its way.
        }

        // In place: the picture that landed dissolves into the real desktop under it.
        active.DropPassedPictures();
        double settled = (elapsed - DesktopSlides.DurationMs) / SettleMs;
        if (settled >= 1)
        {
            return true;
        }

        active.Pictures[^1].SetOpacity((byte)Math.Round(255 * (1 - settled)));
        active.Settling = true;
        return false;
    }

    /// <summary>
    /// Notes how long a row's moves took in one frame, for the log: the longer, the likelier the compositor drew a frame
    /// in the middle of them (the thread held up). Slide thread only.
    /// </summary>
    private void NoteMoves(long ticks)
    {
        double ms = ticks * 1000.0 / Stopwatch.Frequency;
        _slowestMovesMs = Math.Max(_slowestMovesMs, ms);
        _slowMoves += ms > SlowMovesMs ? 1 : 0;
    }

    /// <summary>Moves a swap's picture one frame along its way to the other monitor; returns <see langword="true"/> when done.</summary>
    private static bool StepTravel(Active active, ScreenRect target, long now)
    {
        if (active.MotionStart == 0)
        {
            active.MotionStart = now;
        }

        double elapsed = Stopwatch.GetElapsedTime(active.MotionStart, now).TotalMilliseconds;
        var picture = active.Pictures[0];
        var from = active.Area;
        int toLeft = target.Left + ((target.Width - from.Width) / 2); // Centre to centre.
        int toTop = target.Top + ((target.Height - from.Height) / 2);
        double progress = DesktopSlides.Progress(elapsed, DesktopSlides.DurationMs);
        picture.MoveTo(
            from.Left + (int)Math.Round(progress * (toLeft - from.Left)),
            from.Top + (int)Math.Round(progress * (toTop - from.Top)));
        if (elapsed < DesktopSlides.DurationMs)
        {
            return false;
        }

        // Landed over the stage: it goes now, or dissolving over it would dim the picture.
        active.Backdrop?.Dispose();
        active.Backdrop = null;
        double settled = (elapsed - DesktopSlides.DurationMs) / SettleMs;
        if (settled >= 1)
        {
            return true;
        }

        picture.SetOpacity((byte)Math.Round(255 * (1 - settled)));
        return false;
    }

    /// <summary>Fades the old picture one frame; returns <see langword="true"/> when it is gone.</summary>
    private static bool StepFade(Active active, long now)
    {
        if (active.MotionStart == 0)
        {
            active.MotionStart = now;
        }

        double t = Stopwatch.GetElapsedTime(active.MotionStart, now).TotalMilliseconds / DesktopSlides.FadeDurationMs;
        if (t >= 1)
        {
            return true;
        }

        active.Pictures[0].SetOpacity((byte)Math.Round(255 * (1 - t)));
        return false;
    }

    /// <summary>
    /// Captures each sliding monitor's new desktop from under its cover and adds that picture to the end of its row,
    /// just under the others, ready to slide in; the row then heads for it. A monitor whose capture fails just
    /// uncovers its new desktop.
    /// </summary>
    /// <summary>Captures the new desktops and slides their pictures in.</summary>
    /// <param name="waiting">The slides waiting for them.</param>
    /// <param name="notify">Whether to say on the UI thread that no slide awaits a capture any more.</param>
    /// <param name="mayRetake">Whether to give up the pictures, and wait, while a window the switch showed looks undrawn in them.</param>
    /// <returns><see langword="true"/> if they were taken; <see langword="false"/> if they are to be taken again.</returns>
    private bool CaptureNewDesktops(List<Active> waiting, bool notify = true, bool mayRetake = false)
    {
        long from = Stopwatch.GetTimestamp();
        var images = waiting.ConvertAll(a => ScreenImage.Capture(a.IncomingArea ?? a.Area));
        var undrawn = new List<Undrawn>();
        for (int i = 0; i < waiting.Count; i++)
        {
            if (images[i] is { } image)
            {
                undrawn.AddRange(UndrawnWindows(image, waiting[i]));
            }
        }

        double sinceSwitch = Stopwatch.GetElapsedTime(waiting[0].StartedAt, from).TotalMilliseconds;
        if (undrawn.Count > 0 && mayRetake && sinceSwitch < PaintWait.MaxDrawWaitMs)
        {
            foreach (var image in images)
            {
                image?.Dispose();
            }

            foreach (var active in waiting)
            {
                active.Retakes++;
            }

            return false;
        }

        string taskbar = string.Empty;
        var plain = new List<string>();
        var fullSizeOnly = new List<string>();
        for (int i = 0; i < waiting.Count; i++)
        {
            var active = waiting[i];
            active.AwaitingCapture = false;
            if (images[i] is { } taken)
            {
                fullSizeOnly.AddRange(UndrawnAtFullSizeOnly(taken, active));
            }

            if (WindowInspector.IsTaskbarCovered(active.IncomingArea ?? active.Area) is { } covered)
            {
                taskbar = covered ? " (taskbar hidden in it)" : " (taskbar showing in it)"; // For the log.
            }

            ScreenCover? incoming = null;
            var prepared = active.Incoming;
            active.Incoming = null;
            if (images[i] is { } image)
            {
                using (image)
                {
                    plain.AddRange(PlainWindows(image, active.Shown));
                    active.DropPassedPictures();
                    int offset = active.OffsetOf(active.Pictures.Count);
                    if (prepared is not null && prepared.Area == image.Source && prepared.Show(image, offset))
                    {
                        incoming = prepared;
                        prepared = null;
                    }
                    else
                    {
                        incoming = ScreenCover.Show(image, offset, below: active.Pictures[0], hiddenFromCapture: true);
                    }
                }
            }

            prepared?.Dispose();

            if (incoming is not null)
            {
                active.Pictures.Add(incoming);
                active.HeadFor(active.Pictures.Count - 1);
            }
            else
            {
                active.Uncovering = true;
                active.HeadFor(active.Pictures.Count); // Every picture slides off.
            }
        }

        _captureNote = string.Create(
            CultureInfo.InvariantCulture,
            $"Switch landed after {Stopwatch.GetElapsedTime(waiting[0].StartedAt, waiting[0].LandedAt).TotalMilliseconds:0} ms; new desktop{taskbar} captured {Stopwatch.GetElapsedTime(waiting[0].StartedAt, from).TotalMilliseconds:0} ms after the switch, in {Stopwatch.GetElapsedTime(from).TotalMilliseconds:0.0} ms{(waiting.TrueForAll(a => !a.Uncovering) ? string.Empty : " (some failed: uncovered instead)")}.{(plain.Count == 0 ? string.Empty : $" Plain in it, maybe not drawn yet: {string.Join(", ", plain)}.")}{DrawWaitNote(waiting[0].Retakes, undrawn, sinceSwitch)}{(fullSizeOnly.Count == 0 ? string.Empty : $" Drawn, though measured at full size (as before #36) it looked undrawn: {string.Join(", ", fullSizeOnly)}.")}");
        if (notify)
        {
            UpdateAwaitingCapture();
        }

        return true;
    }

    /// <summary>
    /// For the log: how often the new desktop was taken again while a window in it hadn't drawn. A window slid in
    /// undrawn has where its pictures held detail, before and now (one bit per cell of <see cref="WindowDetail"/>): a
    /// window that drew nothing has none now, or only its top row.
    /// </summary>
    private static string DrawWaitNote(int retakes, List<Undrawn> undrawn, double sinceSwitch) =>
        undrawn.Count > 0
            ? string.Create(CultureInfo.InvariantCulture, $" Not drawn yet in it{(retakes > 0 ? $" after {retakes} retakes" : string.Empty)}, slid in as it was: {string.Join(", ", undrawn.Select(u => $"{u.Name} (detail {u.Before.Cells:X16} before, {u.Now.Cells:X16} now)"))}.")
            : retakes > 0
                ? string.Create(CultureInfo.InvariantCulture, $" Taken {retakes + 1} times, {sinceSwitch:0} ms after the switch, until the windows in it had drawn.")
                : string.Empty;

    /// <summary>
    /// The windows a switch showed that look as if they haven't drawn since in the new desktop's picture: much of what
    /// held detail in their pictures from before they were hidden is one flat color in it (design §6.2).
    /// </summary>
    /// <remarks>
    /// The new desktop's picture is measured at the size of each window's earlier picture, card-sized and smooth: at
    /// full size, thin text on a plain page (a terminal, an editor, a chat list) fell between the points measured, and a
    /// window that had drawn looked undrawn until the wait ran out (#36).
    /// </remarks>
    private static IEnumerable<Undrawn> UndrawnWindows(ScreenImage image, Active active)
    {
        foreach (var window in active.Shown)
        {
            nint handle = (nint)window.Handle;
            if (active.DrawnBefore.TryGetValue(window, out var before)
                && WindowInspector.IsVisible(handle) && !WindowInspector.IsMinimized(handle)
                && WindowInspector.TryGetFrame(handle, out var frame, out _)
                && image.DetailOf(frame, before.Width, before.Height) is { } now && WindowDetail.LooksUndrawn(before, now))
            {
                yield return new Undrawn(AppName(window, handle), before, now);
            }
        }
    }

    /// <summary>
    /// For the log, to compare with the check before #36: the windows that look drawn measured at their earlier
    /// picture's size, but undrawn measured at full size, as the check did then (it waited for them to the limit).
    /// </summary>
    private static IEnumerable<string> UndrawnAtFullSizeOnly(ScreenImage image, Active active)
    {
        foreach (var window in active.Shown)
        {
            nint handle = (nint)window.Handle;
            if (active.DrawnBefore.TryGetValue(window, out var before)
                && WindowInspector.IsVisible(handle) && !WindowInspector.IsMinimized(handle)
                && WindowInspector.TryGetFrame(handle, out var frame, out _)
                && image.DetailOf(frame) is { } fullSize && WindowDetail.LooksUndrawn(before, fullSize)
                && image.DetailOf(frame, before.Width, before.Height) is { } scaled && !WindowDetail.LooksUndrawn(before, scaled))
            {
                yield return AppName(window, handle);
            }
        }
    }

    private static string AppName(WindowId window, nint handle) =>
        WindowInspector.GetAppPath(window) is { } path ? System.IO.Path.GetFileNameWithoutExtension(path) : WindowInspector.GetClassName(handle);

    /// <summary>
    /// The windows a switch showed that are all one color in the new desktop's picture, as an app that hasn't drawn
    /// since it was shown looks (a WebView2 app after being hidden a while, design §6.2), for the log.
    /// </summary>
    private static IEnumerable<string> PlainWindows(ScreenImage image, WindowId[] shown)
    {
        foreach (var window in shown)
        {
            nint handle = (nint)window.Handle;
            if (WindowInspector.IsVisible(handle) && !WindowInspector.IsMinimized(handle)
                && WindowInspector.TryGetFrame(handle, out var frame, out _) && image.IsPlain(frame, out uint color))
            {
                yield return string.Create(CultureInfo.InvariantCulture, $"{AppName(window, handle)} (#{color:X6})");
            }
        }
    }

    private void Remove(int index)
    {
        var active = _active[index];
        active.Dispose();
        _active.RemoveAt(index);
        UpdateAwaitingCapture();
    }

    private void RemoveAll()
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            Remove(i);
        }

        _onScreen = 0;
        Report(cutShort: true);
    }

    /// <summary>
    /// Notes whether a slide still has to capture its new desktop; says so on the UI thread when that is over.
    /// </summary>
    private void UpdateAwaitingCapture()
    {
        bool awaiting = _active.Exists(a => a.AwaitingCapture);
        if (_awaitingCapture && !awaiting)
        {
            _ui?.Post(_ => NewDesktopsCaptured?.Invoke(this, EventArgs.Empty), null);
        }

        _awaitingCapture = awaiting;
    }

    /// <summary>Hands the frame times of the animation that just ended to the UI thread, for the log.</summary>
    private void Report(bool cutShort)
    {
        string? note = _captureNote;
        int carriedOn = _carriedOn;
        int slowMoves = _slowMoves;
        string? cutShortBy = _cutShortBy;
        _cutShortBy = null;
        double slowestMovesMs = _slowestMovesMs;
        _captureNote = null;
        _carriedOn = 0;
        _slowMoves = 0;
        _slowestMovesMs = 0;
        if (_timing.Frames == 0)
        {
            return;
        }

        string report = _timing.Report(!cutShort ? "Desktop slide" : cutShortBy is null ? "Desktop slide (cut short)" : $"Desktop slide (cut short by {cutShortBy})");
        if (slowMoves > 0)
        {
            report = string.Create(
                CultureInfo.InvariantCulture,
                $"{report} Moving the pictures was held up in {slowMoves} frames (longest {slowestMovesMs:0.0} ms): a frame may have shown them half moved.");
        }

        if (carriedOn > 0)
        {
            report = string.Create(CultureInfo.InvariantCulture, $"{report} Carried on through {carriedOn} more switches.");
        }

        if (note is not null)
        {
            report = $"{report} Last {char.ToLowerInvariant(note[0])}{note[1..]}";
        }

        _timing = new FrameTiming();
        _ui?.Post(_ => Measured?.Invoke(this, report), null);
    }

    private enum StepResult
    {
        /// <summary>Nothing moving: covered, waiting for a switch or a capture.</summary>
        Idle,

        /// <summary>Waiting for the new desktop to paint, or capturing it.</summary>
        Waiting,

        /// <summary>A slide or fade moved one frame.</summary>
        Moved,
    }

    /// <summary>A window the switch showed that looks undrawn in the new desktop's picture, for the log.</summary>
    /// <param name="Name">Its app.</param>
    /// <param name="Before">Where its earlier picture held detail.</param>
    /// <param name="Now">Where it holds detail now, measured at that picture's size.</param>
    private sealed record Undrawn(string Name, WindowDetail Before, WindowDetail Now);

    /// <summary>One monitor's slide: its row of pictures (or a swap's or a fade's single picture) and where it is.</summary>
    private sealed class Active(ScreenCover first, SlideDirection direction, bool fade, long coveredAt) : IDisposable
    {
        /// <summary>
        /// Gets the pictures in a row, the first one where the slide began; the row scrolls toward the last (it moves
        /// left for <see cref="SlideDirection.Left"/>). A swap or a fade has just one.
        /// </summary>
        public List<ScreenCover> Pictures { get; } = [first];

        public ScreenRect Area { get; } = first.Area;

        public SlideDirection Direction { get; } = direction;

        public bool Fade { get; } = fade;

        /// <summary>Gets the work area a swap's picture travels to; <see langword="null"/> when it slides.</summary>
        public ScreenRect? TravelTo { get; init; }

        /// <summary>Gets the area new desktops are captured from, when it isn't <see cref="Area"/> (same left and width).</summary>
        public ScreenRect? IncomingArea { get; init; }

        /// <summary>Gets or sets the cover made ready for the new desktop's picture (transparent until shown).</summary>
        public ScreenCover? Incoming { get; set; }

        /// <summary>Gets or sets the black stage under a swap's picture, over the monitor it leaves.</summary>
        public ScreenCover? Backdrop { get; set; }

        /// <summary>Gets or sets when it was covered, or carried on: its switch must come within a second of that.</summary>
        public long CoveredAt { get; set; } = coveredAt;

        /// <summary>Gets or sets a value indicating whether a switch's new desktop is still to be captured.</summary>
        public bool AwaitingCapture { get; set; }

        /// <summary>Gets or sets since when a new desktop has been awaited, through every switch carried on meanwhile.</summary>
        public long AwaitingSince { get; set; }

        /// <summary>Gets or sets when the switch was done; 0 until then.</summary>
        public long StartedAt { get; set; }

        /// <summary>Gets or sets the windows the last switch showed.</summary>
        public WindowId[] Shown { get; set; } = [];

        /// <summary>Gets or sets where the shown windows' pictures from before they were hidden held detail.</summary>
        public Dictionary<WindowId, WindowDetail> DrawnBefore { get; set; } = [];

        /// <summary>Gets or sets how many times the new desktop's picture was given up because a window hadn't drawn.</summary>
        public int Retakes { get; set; }

        /// <summary>Gets or sets what the switch changed, to tell when it has landed.</summary>
        public SwitchLanding? Landing { get; set; }

        /// <summary>Gets or sets the landing of an earlier switch carried on before it landed: the next one waits for it too.</summary>
        public SwitchLanding? Unlanded { get; set; }

        /// <summary>Gets or sets when the switch had landed (or the wait for it was given up); 0 until then.</summary>
        public long LandedAt { get; set; }

        /// <summary>Gets or sets how many frames were drawn since it landed.</summary>
        public int FramesWaited { get; set; }

        /// <summary>Gets or sets how far the row has scrolled, in pixels (a picture's width per picture).</summary>
        public double Position { get; set; }

        /// <summary>Gets or sets where the current motion started and where it ends, in the same pixels.</summary>
        public double From { get; set; }

        /// <summary>Gets or sets where the current motion ends.</summary>
        public double To { get; set; }

        /// <summary>Gets or sets when the current motion's first frame was; 0 before it moves.</summary>
        public long MotionStart { get; set; }

        /// <summary>Gets or sets a value indicating whether the current motion carries on at speed from one before.</summary>
        public bool Glides { get; set; }

        /// <summary>Gets or sets a value indicating whether the picture that landed is dissolving.</summary>
        public bool Settling { get; set; }

        /// <summary>Gets or sets a value indicating whether the new desktop couldn't be captured: the row slides off.</summary>
        public bool Uncovering { get; set; }

        private int Width => Area.Width;

        /// <summary>Gets where a picture of the row sits, as an offset for <see cref="ScreenCover.Slide"/>.</summary>
        public int OffsetOf(int index)
        {
            int sign = Direction == SlideDirection.Left ? -1 : 1;
            return (int)Math.Round(sign * (Position - (index * (double)Width)));
        }

        /// <summary>
        /// Puts every picture of the row where the scroll position says, the last first. Each picture is a window moved
        /// on its own, and the compositor can draw a frame between two of the moves (the thread held up for a few
        /// milliseconds): moved last to first, the row only ever moves forward, so such a frame shows two pictures
        /// overlapping by a few pixels, never a gap with the desktop under them showing through
        /// (<c>tools/Deskswap.CaptureBench seams</c>).
        /// </summary>
        /// <returns>How long the moves took, in <see cref="Stopwatch"/> ticks.</returns>
        public long PlaceRow()
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = Pictures.Count - 1; i >= 0; i--)
            {
                Pictures[i].Slide(OffsetOf(i));
            }

            return Stopwatch.GetTimestamp() - start;
        }

        /// <summary>Starts moving toward a picture of the row (from the next frame), at speed if it was moving.</summary>
        public void HeadFor(int index)
        {
            Glides = MotionStart != 0 && Position != To;
            From = Position;
            To = index * (double)Width;
            MotionStart = 0;
        }

        /// <summary>
        /// Prepares to carry on with another switch the same way: its new desktop will be captured and join the row.
        /// The row keeps moving meanwhile. Returns <see langword="false"/> if it can't (a swap, a fade, or sliding off).
        /// </summary>
        public bool CarryOn(long now)
        {
            if (Fade || TravelTo is not null || Uncovering)
            {
                return false;
            }

            if (Settling)
            {
                Settling = false;
                Pictures[^1].SetOpacity(255); // Back to solid: the row moves on from it.
            }

            if (!AwaitingCapture)
            {
                AwaitingSince = now;
            }

            AwaitingCapture = true;
            if (Landing is { } landing)
            {
                Unlanded = LandedAt == 0 && !landing.HasLanded()
                    ? (Unlanded is { } before ? before.Then(landing) : landing)
                    : null;
            }
            StartedAt = 0;
            Landing = null;
            LandedAt = 0;
            FramesWaited = 0;
            CoveredAt = now;
            return true;
        }

        /// <summary>Removes the pictures the row has scrolled all the way past (they are off screen), keeping its place.</summary>
        public void DropPassedPictures()
        {
            while (Pictures.Count > 1 && Position >= Width)
            {
                Pictures[0].Dispose();
                Pictures.RemoveAt(0);
                Position -= Width;
                From -= Width;
                To -= Width;
            }
        }

        public void Dispose()
        {
            Incoming?.Dispose();
            Incoming = null;
            Backdrop?.Dispose();
            foreach (var picture in Pictures)
            {
                picture.Dispose();
            }

            Pictures.Clear();
        }
    }

    private sealed class Command(Action action) : IDisposable
    {
        private int _released;

        public Action Action { get; } = action;

        public ManualResetEventSlim Done { get; } = new();

        /// <summary>Signals completion; the waiter may have given up and disposed it already.</summary>
        public void Complete()
        {
            if (Volatile.Read(ref _released) == 0)
            {
                try
                {
                    Done.Set();
                }
                catch (ObjectDisposedException)
                {
                    // The waiter timed out and released it.
                }
            }
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _released, 1);
            Done.Dispose();
        }
    }
}

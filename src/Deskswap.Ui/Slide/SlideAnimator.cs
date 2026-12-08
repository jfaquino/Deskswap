using System.Diagnostics;
using System.Windows;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Overview;

namespace Deskswap.Ui.Slide;

/// <summary>A monitor's picture to slide away: what it showed right before it switched desktops.</summary>
/// <param name="Image">The picture, of the monitor's work area (the taskbar stays put).</param>
/// <param name="Direction">Which way it moves.</param>
public sealed record SlideCover(ScreenImage Image, SlideDirection Direction);

/// <summary>
/// The slide animation when a monitor switches desktops from a shortcut (design §6.2, overview-ux.md §7). Before the
/// switch, each switching monitor is covered with its own picture (<see cref="Cover"/>); the switch then happens
/// underneath, at full speed, and the picture slides off (<see cref="Start"/>), uncovering the new desktop. With Windows
/// "Animation effects" off it fades instead, in half the time. It is purely cosmetic: it never takes focus or the
/// mouse, never delays the switch, and <see cref="FinishAll"/> removes it at once.
/// </summary>
/// <remarks>
/// The covers live on a thread of their own that moves them once per frame the compositor draws (<c>DwmFlush</c>),
/// like the overview's live previews (overview-ux.md §9), so work on the UI thread (the switch's window events, the
/// indicator) never makes them stutter. Use the public members from the UI thread; events are raised there too.
/// </remarks>
public sealed class SlideAnimator : IDisposable
{
    /// <summary>How long the UI thread waits for the slide thread; past this, the slide is given up, never the switch.</summary>
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>A cover that hasn't started moving by then is removed (e.g. the switch failed after covering).</summary>
    private const double MaxCoveredMs = 1000;

    private readonly Lock _gate = new();
    private readonly Queue<Command> _commands = [];
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly SynchronizationContext? _ui;
    private readonly List<Active> _active = []; // Slide thread only.
    private FrameTiming _timing = new(); // Slide thread only.
    private Thread? _thread;
    private volatile int _onScreen;
    private volatile bool _stopping;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="SlideAnimator"/> class.</summary>
    /// <param name="ui">The UI thread's context, where events are raised.</param>
    public SlideAnimator(SynchronizationContext? ui) => _ui = ui;

    /// <summary>Raised after each animation with how smoothly it ran (frame times), for the log.</summary>
    public event EventHandler<string>? Measured;

    /// <summary>Raised if the slide thread failed; its covers are gone by then.</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>Gets a value indicating whether a cover is on screen.</summary>
    public bool IsActive => _onScreen > 0;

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
            return 0;
        }

        bool fade = !SystemParameters.ClientAreaAnimation; // Reduced motion (overview-ux.md §7, §8).
        int shown = 0;
        bool done = Run(() =>
        {
            long now = Stopwatch.GetTimestamp();
            foreach (var request in covers)
            {
                if (ScreenCover.Show(request.Image) is { } cover)
                {
                    _active.Add(new Active(cover, request.Direction, fade, now));
                    shown++;
                }
            }

            _onScreen = _active.Count;
        });
        return done ? shown : 0;
    }

    /// <summary>Starts the covers moving: call right after the switch.</summary>
    public void Start()
    {
        if (_disposed || !IsActive)
        {
            return;
        }

        Post(() =>
        {
            foreach (var active in _active)
            {
                active.Moving = true;
            }
        });
    }

    /// <summary>
    /// Removes every cover now, wherever its animation is (a new shortcut, the overview opening, pause, an error).
    /// Returns once they are gone.
    /// </summary>
    /// <returns><see langword="true"/> if one was on screen (it may still be in the last frame drawn).</returns>
    public bool FinishAll()
    {
        bool pending;
        lock (_gate)
        {
            pending = _commands.Count > 0;
        }

        if (_disposed || (!IsActive && !pending))
        {
            return false;
        }

        bool any = false;
        Run(() =>
        {
            any = _active.Count > 0;
            RemoveAll();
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
                if (_active.Count == 0)
                {
                    _wake.WaitOne();
                    continue;
                }

                ScreenCover.PumpMessages();
                long now = Stopwatch.GetTimestamp();
                bool moved = Step(now);
                _onScreen = _active.Count;
                if (moved)
                {
                    _timing.Frame(now);
                    _timing.Work(Stopwatch.GetTimestamp() - now);
                    if (_active.Count == 0)
                    {
                        Report(cutShort: false);
                    }

                    ScreenCapture.WaitForCompositor(); // One step per composed frame.
                }
                else
                {
                    _wake.WaitOne(4); // Covered, waiting for the switch to finish: keep handling window messages.
                }
            }
#pragma warning disable CA1031 // Any failure must take the covers off the screen; an exception here would end the process.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                RemoveAll();
                _ui?.Post(_ => Failed?.Invoke(this, ex), null);
            }
        }

        RemoveAll();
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

    /// <summary>Moves each cover one frame along; removes those that are done.</summary>
    /// <returns><see langword="true"/> if any cover moved.</returns>
    private bool Step(long now)
    {
        bool moved = false;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var active = _active[i];
            if (!active.Moving)
            {
                if (Stopwatch.GetElapsedTime(active.CoveredAt, now).TotalMilliseconds > MaxCoveredMs)
                {
                    Remove(i);
                }

                continue;
            }

            moved = true;
            if (active.Start == 0)
            {
                active.Start = now; // Timed from its first frame, so a late start never skips ahead.
            }

            double elapsed = Stopwatch.GetElapsedTime(active.Start, now).TotalMilliseconds;
            if (active.Fade)
            {
                double t = elapsed / DesktopSlides.FadeDurationMs;
                if (t >= 1)
                {
                    Remove(i);
                }
                else
                {
                    active.Cover.SetOpacity((byte)Math.Round(255 * (1 - t)));
                }

                continue;
            }

            double progress = DesktopSlides.Progress(elapsed, DesktopSlides.DurationMs);
            if (progress >= 1)
            {
                Remove(i);
                continue;
            }

            int distance = (int)Math.Round(progress * active.Cover.Area.Width);
            active.Cover.Slide(active.Direction == SlideDirection.Left ? -distance : distance);
        }

        return moved;
    }

    private void Remove(int index)
    {
        _active[index].Cover.Dispose();
        _active.RemoveAt(index);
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

    /// <summary>Hands the frame times of the animation that just ended to the UI thread, for the log.</summary>
    private void Report(bool cutShort)
    {
        if (_timing.Frames == 0)
        {
            return;
        }

        string report = _timing.Report(cutShort ? "Desktop slide (cut short)" : "Desktop slide");
        _timing = new FrameTiming();
        _ui?.Post(_ => Measured?.Invoke(this, report), null);
    }

    private sealed class Active(ScreenCover cover, SlideDirection direction, bool fade, long coveredAt)
    {
        public ScreenCover Cover { get; } = cover;

        public SlideDirection Direction { get; } = direction;

        public bool Fade { get; } = fade;

        public long CoveredAt { get; } = coveredAt;

        public bool Moving { get; set; }

        public long Start { get; set; }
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

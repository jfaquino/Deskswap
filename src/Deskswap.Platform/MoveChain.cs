using System.Diagnostics;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>A window to move to another monitor after a switch, with the owned windows that go along (design §7).</summary>
/// <param name="Window">The window, on screen.</param>
/// <param name="From">The monitor it is on.</param>
/// <param name="To">The monitor it goes to.</param>
/// <param name="Primary">The primary monitor (window placements are relative to it).</param>
/// <param name="Owned">Its owned windows on screen, moved right after it.</param>
/// <param name="Bounds">Where to put it (<see cref="WindowRelocation.Bounds"/>), or <see langword="null"/>.</param>
public sealed record QueuedMove(WindowId Window, DisplayMonitor From, DisplayMonitor To, DisplayMonitor Primary, IReadOnlyList<WindowId> Owned, ScreenRect? Bounds = null);

/// <summary>How a switch's moves after it went (design §12), for the log.</summary>
/// <param name="InOrder">The windows, in the order they were moved (taskbar order).</param>
/// <param name="EachMs">How long each window's move took, in the same order (0 for one never moved).</param>
/// <param name="LandedMs">How long after they were handed over the last one was moved.</param>
/// <param name="Failed">How many Windows refused to move (the window was gone, or is elevated).</param>
/// <param name="Cancelled">How many were dropped before being moved (the displays changed, or Deskswap paused).</param>
/// <param name="WaitedMs">How long the first move waited for earlier ones still being made.</param>
public sealed record MovesResult(IReadOnlyList<WindowId> InOrder, IReadOnlyList<double> EachMs, double LandedMs, int Failed, int Cancelled, double WaitedMs);

/// <summary>
/// Moves the windows a switch leaves on screen to another monitor (a swap's, design §3.5) after the switch, one after
/// another in the order given, on a thread of its own. Each move is a synchronous call into the window's app (a
/// maximized window's place can't be changed any other way): made by the switch itself, a swap of 10 windows took
/// 64–140 ms. Made one after another, the windows still get their buttons on the other monitor's taskbar in order
/// (design §9). An app that doesn't respond holds up only the moves after its own.
/// </summary>
/// <remarks>
/// <see cref="Post"/>, <see cref="Cancel"/>, <see cref="InFlight"/> and <see cref="WaitIdle"/> may be called from any
/// thread (the UI thread does); <see cref="Completed"/> is raised on the queue's thread. A lock keeps them apart; it is
/// never held during a move.
/// </remarks>
public sealed class MoveChain : IDisposable
{
    private readonly Lock _lock = new();
    private readonly List<Pending> _pending = []; // Not moved yet, in order; the one being moved stays first.
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly ManualResetEventSlim _idle = new(initialState: true);
    private readonly Thread _thread;
    private Pending? _current;
    private volatile bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="MoveChain"/> class and starts its thread.</summary>
    public MoveChain()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Deskswap move chain" };
        _thread.Start();
    }

    /// <summary>Raised on the queue's thread once a batch's last window was moved, or the rest were dropped.</summary>
    public event EventHandler<MovesResult>? Completed;

    /// <summary>Gets a value indicating whether windows are still to be moved.</summary>
    public bool IsMoving
    {
        get
        {
            lock (_lock)
            {
                return _pending.Count > 0;
            }
        }
    }

    /// <summary>Gets the monitor each window not moved yet is going to (the last one, if it is queued twice).</summary>
    public IReadOnlyDictionary<WindowId, MonitorId> InFlight
    {
        get
        {
            lock (_lock)
            {
                var inFlight = new Dictionary<WindowId, MonitorId>();
                foreach (var pending in _pending)
                {
                    inFlight[pending.Move.Window] = pending.Move.To.Id;
                }

                return inFlight;
            }
        }
    }

    /// <summary>Hands over a batch of moves, made in this order after any still queued. Returns at once.</summary>
    /// <param name="moves">The moves, in taskbar order.</param>
    public void Post(IReadOnlyList<QueuedMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (moves.Count == 0)
        {
            return;
        }

        var batch = new Batch(moves, Stopwatch.GetTimestamp());
        lock (_lock)
        {
            batch.WaitedBehind = _pending.Count > 0;
            _pending.AddRange(moves.Select((m, i) => new Pending(m, batch, i)));
            _idle.Reset();
        }

        _wake.Set();
    }

    /// <summary>Drops the moves not started yet; the one being made, if any, still finishes.</summary>
    public void Cancel()
    {
        List<Pending> dropped;
        lock (_lock)
        {
            dropped = [.. _pending.Where(p => p != _current)];
            _pending.RemoveAll(p => p != _current);
            if (_pending.Count == 0)
            {
                _idle.Set();
            }
        }

        foreach (var batch in dropped.GroupBy(p => p.Batch).Select(g => g.Key))
        {
            lock (_lock)
            {
                batch.Cancelled += dropped.Count(p => p.Batch == batch);
            }

            Finish(batch, dropped.Where(p => p.Batch == batch).Select(p => p.Index));
        }
    }

    /// <summary>Waits until every queued window has been moved, or for at most a while.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns><see langword="true"/> if nothing is left to move.</returns>
    public bool WaitIdle(TimeSpan timeout) => _idle.Wait(timeout);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Cancel();
        _disposed = true;
        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(1)); // A move into an app that doesn't respond may never return.
    }

    private void Run()
    {
        while (true)
        {
            _wake.WaitOne();
            if (_disposed)
            {
                return;
            }

            while (TakeNext() is { } next)
            {
                long started = Stopwatch.GetTimestamp();
                var move = next.Move;
                bool moved = WindowOperations.Relocate(move.Window, move.From, move.To, move.Primary, move.Bounds);
                foreach (var owned in move.Owned)
                {
                    WindowOperations.Relocate(owned, move.From, move.To, move.Primary);
                }

                long done = Stopwatch.GetTimestamp();
                lock (_lock)
                {
                    next.Batch.EachMs[next.Index] = Stopwatch.GetElapsedTime(started, done).TotalMilliseconds;
                    next.Batch.Failed += moved ? 0 : 1;
                    next.Batch.LastDone = done;
                    if (next.Index == 0)
                    {
                        next.Batch.FirstStarted = started;
                    }

                    _pending.Remove(next);
                    _current = null;
                    if (_pending.Count == 0)
                    {
                        _idle.Set();
                    }
                }

                Finish(next.Batch, [next.Index]);
            }
        }
    }

    private Pending? TakeNext()
    {
        lock (_lock)
        {
            _current = _pending.Count > 0 && !_disposed ? _pending[0] : null;
            return _current;
        }
    }

    /// <summary>Notes windows of a batch as done (moved or dropped), and reports the batch once all are.</summary>
    private void Finish(Batch batch, IEnumerable<int> indexes)
    {
        MovesResult? result = null;
        lock (_lock)
        {
            batch.Done += indexes.Count();
            if (batch.Done == batch.Moves.Count && !batch.Reported)
            {
                batch.Reported = true;
                result = new MovesResult(
                    [.. batch.Moves.Select(m => m.Window)],
                    [.. batch.EachMs],
                    batch.LastDone == 0 ? 0 : Stopwatch.GetElapsedTime(batch.PostedAt, batch.LastDone).TotalMilliseconds,
                    batch.Failed,
                    batch.Cancelled,
                    batch.WaitedBehind && batch.FirstStarted != 0 ? Stopwatch.GetElapsedTime(batch.PostedAt, batch.FirstStarted).TotalMilliseconds : 0);
            }
        }

        if (result is not null)
        {
            Completed?.Invoke(this, result);
        }
    }

    private sealed class Batch(IReadOnlyList<QueuedMove> moves, long postedAt)
    {
        public IReadOnlyList<QueuedMove> Moves { get; } = moves;

        public long PostedAt { get; } = postedAt;

        public double[] EachMs { get; } = new double[moves.Count];

        public long FirstStarted { get; set; }

        public long LastDone { get; set; }

        public bool WaitedBehind { get; set; }

        public int Done { get; set; }

        public int Failed { get; set; }

        public int Cancelled { get; set; }

        public bool Reported { get; set; }
    }

    private sealed record Pending(QueuedMove Move, Batch Batch, int Index);
}

using System.Diagnostics;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>
/// Asks for a switch's shows one after another in taskbar order, each once the window before has shown, so their
/// taskbar buttons come back in order (design §9), on a thread of its own: right after a switch the UI thread is busy
/// for tens of ms (indicators, journal, overview), and following the shows from there held up the second window until
/// it was free. Its own window-shown hook asks for the next show as soon as a window shows, and a timer catches what
/// the hook misses and windows slower than the limit. Nothing here waits for another app.
/// </summary>
/// <remarks>
/// <see cref="Start"/>, <see cref="Finish"/>, <see cref="Cancel"/> and <see cref="TakePosted"/> are called from the
/// UI thread; the sequence is followed on the chain's thread; a lock keeps them apart (it is never held while waiting
/// on anything). <see cref="Completed"/> is raised on the chain's thread.
/// </remarks>
public sealed class ShowChain : IDisposable
{
    private const uint WakeMessage = PInvoke.WM_USER + 1;
    private const uint TimerMs = 10;

    private readonly Lock _lock = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly WINEVENTPROC _onShown; // Rooted for the lifetime of the hook.
    private readonly List<WindowId> _posted = [];
    private readonly List<double> _landedMs = [];
    private uint _threadId;
    private bool _disposed;

    // The current sequence; guarded by _lock.
    private ShowSequence? _sequence;
    private Dictionary<WindowId, nint> _anchors = [];
    private WindowId? _focusAfter;
    private WindowId? _focusWindow;
    private Dictionary<WindowId, IReadOnlyList<(WindowId Window, nint InsertAfter)>> _owned = [];
    private FocusResult? _focus;
    private long _startedAt;
    private WindowId? _lastPosted;
    private long _lastPostedAt;
    private WindowId? _landingNoted;
    private int _windows;
    private int _askedOnEvent;
    private int _askedOnTimer;
    private IReadOnlyList<WindowId> _order = [];

    /// <summary>Initializes a new instance of the <see cref="ShowChain"/> class and starts its thread.</summary>
    public ShowChain()
    {
        _onShown = OnShown;
        _thread = new Thread(Run) { IsBackground = true, Name = "Deskswap show chain" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>Raised on the chain's thread once the last window has shown, or was given up on.</summary>
    public event EventHandler<ShowSequenceResult>? Completed;

    /// <summary>Gets a value indicating whether shows are still to be asked for.</summary>
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _sequence is not null;
            }
        }
    }

    /// <summary>
    /// Starts a sequence: asks for the first show now, on the calling thread, and the others from the chain's thread.
    /// A sequence still running is cut short first (see <see cref="Finish"/>).
    /// </summary>
    /// <param name="inTaskbarOrder">The windows, first button first, each with the window to go below (0: the top).</param>
    /// <param name="focusAfter">The window after whose show focus is set, if any.</param>
    /// <param name="limit">The longest wait for one window before the next is asked for.</param>
    /// <param name="owned">
    /// The owned windows that come back with each window (design §7), each with the window to go below: asked for right
    /// after their owner, and not waited for (they have no taskbar button).
    /// </param>
    /// <param name="focus">
    /// The window to focus then: <paramref name="focusAfter"/> itself, or the dialog it has open (a window with a modal
    /// dialog takes no input). <see langword="null"/> for <paramref name="focusAfter"/>.
    /// </param>
    /// <returns>How focusing went, if the window to focus was the first; otherwise <see langword="null"/>.</returns>
    public FocusResult? Start(
        IReadOnlyList<(WindowId Window, nint InsertAfter)> inTaskbarOrder,
        WindowId? focusAfter,
        TimeSpan limit,
        IReadOnlyDictionary<WindowId, IReadOnlyList<(WindowId Window, nint InsertAfter)>>? owned = null,
        WindowId? focus = null)
    {
        ArgumentNullException.ThrowIfNull(inTaskbarOrder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        WindowId? focusNow;
        lock (_lock)
        {
            FinishLocked([]);
            _sequence = new ShowSequence(inTaskbarOrder.Select(x => x.Window), limit);
            _anchors = inTaskbarOrder.ToDictionary(x => x.Window, x => x.InsertAfter);
            _order = [.. inTaskbarOrder.Select(x => x.Window)];
            _focusAfter = focusAfter;
            _focusWindow = focus ?? focusAfter;
            _owned = owned is null ? [] : owned.ToDictionary(x => x.Key, x => x.Value);
            _focus = null;
            _startedAt = Stopwatch.GetTimestamp();
            _lastPosted = null;
            _landingNoted = null;
            _landedMs.Clear();
            _windows = inTaskbarOrder.Count;
            _askedOnEvent = 0;
            _askedOnTimer = 0;
            focusNow = AdvanceLocked();
        }

        var result = focusNow is { } window ? WindowOperations.Focus((nint)window.Handle) : (FocusResult?)null;
        PInvoke.PostThreadMessage(_threadId, WakeMessage, 0, 0);
        return result;
    }

    /// <summary>
    /// Cuts the sequence short: asks for the shows not asked for yet all at once, except for windows hidden again since
    /// (those stay hidden). The window to focus, if not focused yet, isn't.
    /// </summary>
    /// <param name="except">The windows not to show.</param>
    /// <returns>
    /// The owned windows that were to come back with the windows not shown: they stay hidden, with their owner.
    /// </returns>
    public IReadOnlyList<OwnedWindow> Finish(IEnumerable<WindowId> except)
    {
        ArgumentNullException.ThrowIfNull(except);
        lock (_lock)
        {
            return FinishLocked(except);
        }
    }

    /// <summary>Drops the sequence without asking for the shows left ("Show all windows" shows them).</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            _sequence = null;
            _focusAfter = null;
            _owned = [];
        }
    }

    /// <summary>Takes the windows whose shows were asked for since the last call (they can leave the journal).</summary>
    /// <returns>The windows.</returns>
    public IReadOnlyList<WindowId> TakePosted()
    {
        lock (_lock)
        {
            var posted = _posted.ToList();
            _posted.Clear();
            return posted;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Finish([]);
        _disposed = true;
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(1));
        _ready.Dispose();
    }

    private void Run()
    {
        _threadId = PInvoke.GetCurrentThreadId();
        PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE); // Makes the message queue.
        var hook = PInvoke.SetWinEventHook(
            PInvoke.EVENT_OBJECT_SHOW, PInvoke.EVENT_OBJECT_SHOW, HMODULE.Null, _onShown, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        _ready.Set();
        nuint timer = 0;
        while (PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0)
        {
            if (message.message == WakeMessage && timer == 0)
            {
                timer = PInvoke.SetTimer(HWND.Null, 0, TimerMs, null);
            }
            else if (message.message == PInvoke.WM_TIMER)
            {
                if (!Step(onEvent: false))
                {
                    PInvoke.KillTimer(HWND.Null, timer);
                    timer = 0;
                }

                continue;
            }

            PInvoke.TranslateMessage(message);
            PInvoke.DispatchMessage(message);
        }

        if (timer != 0)
        {
            PInvoke.KillTimer(HWND.Null, timer);
        }

        if (!hook.IsNull)
        {
            PInvoke.UnhookWinEvent(hook);
        }
    }

    private void OnShown(HWINEVENTHOOK hook, uint eventId, HWND hwnd, int idObject, int idChild, uint threadId, uint time)
    {
        if (idObject == 0 && idChild == 0)
        {
            Step(onEvent: true);
        }
    }

    /// <summary>Asks for the next shows if it is time, and reports the end.</summary>
    /// <returns><see langword="true"/> while the sequence goes on.</returns>
    private bool Step(bool onEvent)
    {
        WindowId? focusNow;
        ShowSequenceResult? done = null;
        lock (_lock)
        {
            if (_sequence is null)
            {
                return false;
            }

            int before = _posted.Count;
            focusNow = AdvanceLocked();
            if (_posted.Count != before)
            {
                if (onEvent)
                {
                    _askedOnEvent++;
                }
                else
                {
                    _askedOnTimer++;
                }
            }

            if (focusNow is null && _sequence.IsDone
                && (_lastPosted is not { } last || HasLanded(last) || Stopwatch.GetElapsedTime(_lastPostedAt) >= ChangeApplier.ShowStepLimit))
            {
                done = new ShowSequenceResult(
                    _windows, _sequence.WaitedOut, Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds, _focus, [.. _landedMs], _askedOnEvent, _askedOnTimer, _order);
                _sequence = null;
            }
        }

        if (focusNow is { } window)
        {
            var focus = WindowOperations.Focus((nint)window.Handle);
            lock (_lock)
            {
                _focus = focus;
            }
        }

        if (done is not null)
        {
            Completed?.Invoke(this, done);
            return false;
        }

        return true;
    }

    /// <summary>Asks for every show that is due; returns the window to focus if its show was just asked for.</summary>
    private WindowId? AdvanceLocked()
    {
        if (_sequence is not { } sequence)
        {
            return null;
        }

        WindowId? focusNow = null;
        var now = Stopwatch.GetElapsedTime(_startedAt);
        while (sequence.Next(HasLanded, now) is { } next)
        {
            Post(next);
            if (_focusAfter == next)
            {
                _focusAfter = null;
                focusNow = _focusWindow ?? next;
            }
        }

        return focusNow;
    }

    private List<OwnedWindow> FinishLocked(IEnumerable<WindowId> except)
    {
        if (_sequence is not { } sequence)
        {
            return [];
        }

        // A window hidden again before its show was asked for keeps its owned windows hidden too.
        var dropped = new List<OwnedWindow>();
        foreach (var owner in except)
        {
            if (_owned.Remove(owner, out var owned))
            {
                dropped.AddRange(owned.Select(o => new OwnedWindow(o.Window, owner, IsVisible: false)));
            }
        }

        sequence.Remove(except);
        foreach (var window in sequence.TakeRest())
        {
            Post(window);
        }

        _sequence = null;
        _focusAfter = null;
        _owned = [];
        return dropped;
    }

    private void Post(WindowId window)
    {
        StackingAnchors.Post(window, _anchors.GetValueOrDefault(window));
        _posted.Add(window);
        _lastPosted = window;
        _lastPostedAt = Stopwatch.GetTimestamp();

        // Its owned windows right after it, each below its own anchor, so they come back above it (design §7).
        if (_owned.Remove(window, out var owned))
        {
            foreach (var (follower, anchor) in owned)
            {
                StackingAnchors.Post(follower, anchor);
                _posted.Add(follower);
            }
        }
    }

    /// <summary>Whether a window asked for has shown, or never will (gone, or not responding); notes when.</summary>
    private bool HasLanded(WindowId window)
    {
        bool landed = WindowInspector.IsVisible((nint)window.Handle) || !WindowInspector.IsAlive(window) || WindowInspector.IsHung((nint)window.Handle);
        if (landed && window == _lastPosted && _landingNoted != window)
        {
            _landingNoted = window;
            _landedMs.Add(Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds);
        }

        return landed;
    }
}

/// <summary>How a switch's shows went, asked for one after another in taskbar order (design §9, §12).</summary>
/// <param name="Windows">How many windows were shown.</param>
/// <param name="WaitedOut">How many were asked for before the one before them had shown (it took over the limit).</param>
/// <param name="LandedMs">When the last one had shown (or was given up on), in ms after the switch.</param>
/// <param name="Focus">How focusing went, when the window to focus waited for others; otherwise <see langword="null"/>.</param>
/// <param name="EachLandedMs">When each window was seen shown, in ms after the switch, in the order they were asked for.</param>
/// <param name="AskedOnEvent">How many times the next show was asked for on a window-shown event.</param>
/// <param name="AskedOnTimer">How many times it was asked for on the timer.</param>
/// <param name="InTaskbarOrder">The windows, in the order they were asked for.</param>
public sealed record ShowSequenceResult(
    int Windows,
    int WaitedOut,
    double LandedMs,
    FocusResult? Focus,
    IReadOnlyList<double> EachLandedMs,
    int AskedOnEvent,
    int AskedOnTimer,
    IReadOnlyList<WindowId> InTaskbarOrder);

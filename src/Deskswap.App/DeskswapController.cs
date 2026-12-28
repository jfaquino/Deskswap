using System.Diagnostics;
using System.Globalization;
using Deskswap.App.Resources;
using Deskswap.Core;
using Deskswap.Core.Input;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// The composition root's engine: runs shortcut commands against the <see cref="DesktopPool"/>, applies the
/// resulting changes to real windows, keeps the pool in sync with what's on screen, and fails safe by showing all
/// windows whenever something goes wrong (design §8). Use from the UI thread only.
/// </summary>
internal sealed partial class DeskswapController : IDisposable
{
    /// <summary>Window events are coalesced for this long before the pool is reconciled.</summary>
    private const int EventSettleMs = 40;

    /// <summary>A window that switches desktops this often within <see cref="ActivationWindow"/> is ignored for a while.</summary>
    private const int ActivationLimit = 2;

    private static readonly TimeSpan ActivationWindow = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ActivationCooldown = TimeSpan.FromMinutes(1);

    /// <summary>The displays must look the same for this long before a change is applied.</summary>
    private const int DisplaySettleMs = 750;

    /// <summary>After a display change, windows Windows moves are put back instead of reassigned for this long.</summary>
    private static readonly TimeSpan HoldAfterDisplayChange = TimeSpan.FromSeconds(3);

    private readonly HiddenWindowJournal _journal;
    private readonly ChangeApplier _applier;
    private readonly WindowInspector _inspector = new();
    private readonly LayoutStore _layoutStore = new(AppPaths.Layout, AppFiles.Writer);
    private readonly IndicatorPresenter _indicators = new();
    private readonly WindowEventHook _windowEvents = new();
    private readonly System.Windows.Forms.Timer _eventTimer = new() { Interval = EventSettleMs };
    private readonly Dictionary<WindowId, List<DateTime>> _recentActivations = [];
    private readonly Dictionary<WindowId, DateTime> _activationBlockedUntil = [];
    private readonly System.Windows.Forms.Timer _settleTimer = new() { Interval = DisplaySettleMs };

    /// <summary>The UI thread's context, for the show chain's reports (taken at the first switch, on the UI thread).</summary>
    private SynchronizationContext? _ui;
    private HashSet<long> _knownHandles = [];
    private bool _displaysSettling;

    /// <summary>A window was minimized, restored or resized; its tile in the overview, and its miniature in the settings window, must follow.</summary>
    private bool _overviewStale;
    private string _lastDisplaySignature = string.Empty;
    private DateTime _holdUntil = DateTime.MinValue;
    private bool _elevatedTipShown;
    private bool _elevatedForegroundTipShown;

    /// <summary>How long the message about administrator apps stays on screen: it has two sentences to read.</summary>
    private const int ElevatedNoticeMs = 7000;
    private MonitorLayout _layout;
    private DesktopPool _pool;

    public DeskswapController()
    {
        _journal = new HiddenWindowJournal(AppPaths.Journal);
        _applier = new ChangeApplier(_journal)
        {
            KeepSharedButtons = Environment.GetEnvironmentVariable("DESKSWAP_KEEP_SHARED_BUTTONS") != "off",
        };
        _fingerprints = new WindowFingerprints(_applier.AppIds);
        _layout = MonitorLayout.Capture();
        _pool = DesktopPool.Create(_layout.Ids);
        _eventTimer.Tick += (_, _) =>
        {
            _eventTimer.Stop();
            if (!IsIdle)
            {
                Guard(() => Reconcile(ReconcileMode.FollowActivation));
            }
        };
        _windowEvents.WindowChanged += (_, e) => OnWindowEvent(e);
        _settleTimer.Tick += (_, _) => OnSettleTick();
        _applier.ShowsCompleted += (_, result) => _ui?.Post(_ => Guard(() => OnShowsCompleted(result)), null);
        _applier.MovesCompleted += (_, result) => _ui?.Post(_ => Guard(() => OnMovesCompleted(result)), null);
        _pictureTimer.Tick += (_, _) => Guard(TakeActiveWindowPicture);
        _restoreTimer.Tick += (_, _) => OnRestoreTick();
        _pressTimer.Tick += (_, _) => OnPressTick();
    }

    /// <summary>Raised with a message for the user (shown as a tray notification).</summary>
    public event EventHandler<string>? Notify;

    /// <summary>Raised when the paused state changes.</summary>
    public event EventHandler? PausedChanged;

    /// <summary>Gets a value indicating whether Deskswap is paused (all windows visible, nothing managed).</summary>
    public bool IsPaused { get; private set; }

    /// <summary>
    /// Starts up: shows windows a previous run left hidden, restores the saved layout, re-applies it so windows on
    /// hidden desktops are hidden again (design §8.3, §5.3), then starts listening to window events.
    /// </summary>
    public void Initialize()
    {
        if (_journal.QuarantinedPath is not null)
        {
            Log.Info($"Journal was corrupt and was moved to {_journal.QuarantinedPath}.");
        }

        int recovered = _applier.ShowAll();
        if (recovered > 0)
        {
            Log.Info($"Recovered {recovered} hidden windows at startup.");
            Notify?.Invoke(this, Strings.NotifyRecovered(recovered));
        }

        var snapshot = _layoutStore.Load();
        if (_layoutStore.QuarantinedPath is not null)
        {
            Log.Info($"Layout was corrupt and was moved to {_layoutStore.QuarantinedPath}.");
            Notify?.Invoke(this, Strings.NotifyLayoutReset);
        }

        if (snapshot is not null)
        {
            _pool = DesktopPool.Restore(snapshot, _layout.Ids);
        }

        Log.Info($"Started with {_layout.Monitors.Count} monitors and {_pool.DesktopCount} desktops.");
        StartRestore(snapshot);
        RememberShownDesktops();
        Guard(() => Reconcile(ReconcileMode.Enforce));

        if (!_windowEvents.Start())
        {
            Log.Info("Some window event hooks could not be installed; relying on the periodic sweep.");
        }

        NoteInFront(WindowInspector.ForegroundWindow);
        StartTaskbarLearning();
    }

    /// <summary>Runs a shortcut command on the monitor under the mouse cursor or on the focused window.</summary>
    /// <param name="action">The action from the keyboard hook.</param>
    /// <param name="pressed">When the hook saw the key (a <see cref="Stopwatch"/> timestamp), for the log; 0 if unknown.</param>
    public void Execute(ShortcutAction action, long pressed = 0)
    {
        long started = Stopwatch.GetTimestamp();
        if (action.Command == ShortcutCommand.TogglePause)
        {
            if (IsPaused)
            {
                Resume();
            }
            else
            {
                Pause();
            }

            return;
        }

        if (action.Command == ShortcutCommand.ToggleOverview)
        {
            ToggleOverview();
            return;
        }

        if (action.Command == ShortcutCommand.ToggleAppWindows)
        {
            ToggleAppWindows();
            return;
        }

        if (action.Command == ShortcutCommand.CloseOverview)
        {
            Guard(() => _overview?.HandleEscape());
            return;
        }

        if (IsIdle || _displaysSettling)
        {
            return; // While displays change, monitors and windows are in flux; acting now would be on stale state.
        }

        if (action.Command is ShortcutCommand.PreviousDesktop or ShortcutCommand.NextDesktop or ShortcutCommand.GoToDesktop
            && _overview?.IsOpen == true && _overview.AfterPicturesUnderPreviews(() => Execute(action, pressed)))
        {
            return; // With the overview open, the switch waits a frame or two for the pictures under its previews.
        }

        // A new shortcut ends the current slide at once; slides never queue (design §6.2). One that switches the same
        // monitor the same way again carries it on instead (Apply decides, once it knows where the switch goes).
        FinishOverviewClosing(); // A shortcut during a zoom ends it at once (overview-ux.md §9).
        if (!CommandSlides(action.Command))
        {
            FinishSlides($"a shortcut ({action.Command})");
        }

        Guard(() =>
        {
            // Adopt windows opened since the last pass, so they belong to the desktop they were opened on.
            Reconcile(ReconcileMode.FollowActivation);
            long reconciled = Stopwatch.GetTimestamp();

            if (_layout.MonitorUnderCursor() is not { } monitor)
            {
                return;
            }

            var target = monitor.Id;
            var before = CommandSlides(action.Command) ? _pool.GetDesktops() : null;
            _switchTiming = before is null ? null : new SwitchTiming { Pressed = pressed, Started = started, Reconciled = reconciled };
            var changes = action.Command switch
            {
                ShortcutCommand.PreviousDesktop => _pool.GoToPrevious(target),
                ShortcutCommand.NextDesktop => _pool.GoToNext(target),
                ShortcutCommand.GoToDesktop => _pool.GoTo(target, action.Argument),
                ShortcutCommand.AddDesktop => _pool.AddDesktop(target),
                ShortcutCommand.RemoveDesktop => RemoveFromPool(_pool.GetShownDesktop(target), target),
                ShortcutCommand.MoveWindowToPreviousDesktop => OnFocusedWindow(_pool.MoveWindowToPrevious),
                ShortcutCommand.MoveWindowToNextDesktop => OnFocusedWindow(_pool.MoveWindowToNext),
                ShortcutCommand.MoveWindowToDesktop => OnFocusedWindow(w => _pool.MoveWindowTo(w, action.Argument)),
                ShortcutCommand.TogglePinWindow => TogglePinFocusedWindow(),
                _ => PoolChanges.None,
            };
            NoteSwitchedForRestore(changes);
            try
            {
                Apply(changes, slideFrom: before);
            }
            finally
            {
                _switchTiming = null;
            }
        });
    }

    /// <summary>The periodic safety-net sweep (design §12).</summary>
    public void Tick()
    {
        ResumeIfSessionEndUnanswered();
        if (!IsIdle)
        {
            Guard(() => Reconcile(ReconcileMode.FollowActivation));
        }
    }

    /// <summary>
    /// Reacts to monitors being connected, disconnected or rearranged (design §4): a disconnected monitor's desktop
    /// stays in the pool with its windows hidden, and the monitor gets it back when reconnected.
    /// </summary>
    public void OnDisplaysChanged() => BeginDisplaySettling();

    /// <summary>Shows every window and stops managing them until <see cref="Resume"/> (design §8.4).</summary>
    public void Pause()
    {
        if (IsPaused)
        {
            return;
        }

        FinishSlides("pausing");
        ScreenImage.ReleaseKeptMemory(); // No slide while paused: the memory kept for the next one goes now.
        CloseOverviewNow();
        SaveLayoutNow();
        int shown = _applier.ShowAll();
        IsPaused = true;
        Log.Info($"Paused; showed {shown} hidden windows.");
        PausedChanged?.Invoke(this, EventArgs.Empty);
        Notify?.Invoke(this, Strings.NotifyPaused);
    }

    /// <summary>Resumes managing windows; windows on hidden desktops are hidden again.</summary>
    public void Resume()
    {
        if (!IsPaused)
        {
            return;
        }

        IsPaused = false;
        Log.Info("Resumed.");
        PausedChanged?.Invoke(this, EventArgs.Empty);
        if (!_sessionEnd.IsSuspended) // Otherwise the windows are hidden again if the session end is cancelled.
        {
            Guard(() => Reconcile(ReconcileMode.Enforce));
        }

        UpdatePictureTimer();
    }

    /// <summary>Saves the layout and shows every window. Call on exit.</summary>
    public void Shutdown()
    {
        FinishSlides("exiting");
        ScreenImage.ReleaseKeptMemory();
        _overview?.Dispose();
        _overview = null;
        _windowEvents.Dispose();
        _eventTimer.Stop();
        _settleTimer.Stop();
        _pictureTimer.Stop();
        _restoreTimer.Stop();
        _pressTimer.Stop();
        SaveLayoutNow();
        LogRestoreCutShort();
        int shown = _applier.ShowAll();
        Log.Info($"Exited; showed {shown} hidden windows.");
    }

    public void Dispose()
    {
        _windowEvents.Dispose();
        _taskbarReader?.Dispose();
        _eventTimer.Dispose();
        _settleTimer.Dispose();
        _trimTimer.Dispose();
        _pictureTimer.Dispose();
        _restoreTimer.Dispose();
        _pressTimer.Dispose();
        _indicators.Dispose();
        _overview?.Dispose();
        _slideAnimator?.Dispose();
        _applier.Dispose();
        _journal.Dispose();
    }

    private void OnWindowEvent(WindowEvent e)
    {
        // In the order the events come: a foreground event after this one finds the hide landed (design §5.4).
        if (e.Kind == WindowEventKind.Hidden)
        {
            _applier.NoteHidden(e.Window);
        }

        if (e.Kind == WindowEventKind.Foreground)
        {
            NoteInFront(e.Window); // While paused too: the overview button gives the keyboard back then as well.
        }

        if (IsPaused)
        {
            return;
        }

        // Title changes are frequent (browser tabs, timers); for a managed window only its saved title changes.
        if (e.Kind == WindowEventKind.Renamed && _knownHandles.Contains(e.Window))
        {
            NoteRenamed(e.Window);
            if (!MayChangeRestore(e.Window))
            {
                return;
            }
        }

        if (_sessionEnd.IsSuspended)
        {
            return;
        }

        if (e.Kind is WindowEventKind.TaskbarPressed or WindowEventKind.Foreground)
        {
            OnTaskbarEvent(e);
            if (e.Kind == WindowEventKind.TaskbarPressed)
            {
                return; // Not a window of an app: nothing to reconcile.
            }
        }

        if (e.Kind == WindowEventKind.Foreground)
        {
            NoteForegroundForRestore(e.Window);
            ShowElevatedForegroundTipOnce(e.Window);
            FollowIfBroughtForwardWhileHidden(e.Window);
        }

        // The overview and the settings window show each window's state and shape; they follow these.
        if (e.Kind is WindowEventKind.MinimizeStarted or WindowEventKind.MinimizeEnded or WindowEventKind.MoveSizeEnded)
        {
            _overviewStale = true;
        }

        if (!_eventTimer.Enabled)
        {
            _eventTimer.Start();
        }
    }

    /// <summary>
    /// A window Deskswap hid became the foreground window while still hidden: a Store app's taskbar button stays while
    /// its window is hidden, and clicking it does that. It asks for attention like a window that shows itself, so the
    /// next reconcile switches its monitor to its desktop and shows it in front (design §5.4). Without this the click
    /// would do nothing at all.
    /// </summary>
    /// <param name="window">The new foreground window.</param>
    private void FollowIfBroughtForwardWhileHidden(nint window)
    {
        if (WindowInspector.IsVisible(window) || !WindowInspector.TryGetId(window, out var id))
        {
            return;
        }

        if (_applier.IsHideInFlight(id))
        {
            // Windows passed the focus on to it (the window in front was hidden, or the overview closed) while it was
            // still on screen: not the user asking for it, and following it would undo their switch.
            Log.Info($"In front before its hide landed (Windows passing the focus on): {WindowInspector.GetTitle(window)}. Not followed.");
        }
        else if (_applier.Summon(id))
        {
            Log.Info($"Brought to the front while hidden (its taskbar button?): {WindowInspector.GetTitle(window)}. Following it to its desktop.");
        }
    }

    /// <summary>Stops all window decisions until the displays look the same for <see cref="DisplaySettleMs"/>.</summary>
    private void BeginDisplaySettling()
    {
        _lastDisplaySignature = MonitorLayout.ReadDisplaySignature();
        FinishSlides("the displays changing"); // Covers and overview windows belong to the old layout.
        ScreenImage.ReleaseKeptMemory(); // Kept for the old sizes.
        CloseOverviewNow();
        if (!_displaysSettling)
        {
            _displaysSettling = true;
            Log.Info("Displays are changing; waiting for them to settle.");
        }

        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private void OnSettleTick()
    {
        string signature = MonitorLayout.ReadDisplaySignature();
        if (signature != _lastDisplaySignature)
        {
            _lastDisplaySignature = signature; // Still changing: wait another round.
            return;
        }

        _settleTimer.Stop();
        _displaysSettling = false;
        Guard(() =>
        {
            if (!RefreshDisplays())
            {
                BeginDisplaySettling(); // No monitors yet; keep waiting.
                return;
            }

            _holdUntil = DateTime.UtcNow + HoldAfterDisplayChange;
            if (!IsIdle)
            {
                Reconcile(ReconcileMode.Hold);
            }

            DesktopsChanged?.Invoke(this, EventArgs.Empty); // The monitors themselves may be all that changed.
        });
    }

    /// <summary>
    /// Captures the displays again and, if the set of monitors changed, updates the pool: a disconnected monitor's
    /// desktop is hidden and remembered, a reconnected one gets it back (design §4).
    /// </summary>
    /// <returns><see langword="true"/> if the layout was replaced.</returns>
    private bool RefreshDisplays()
    {
        MonitorLayout layout;
        try
        {
            layout = MonitorLayout.Capture();
        }
        catch (InvalidOperationException)
        {
            return false; // Mid-change with no monitors; the next notification will try again.
        }

        bool sameMonitors = layout.Ids.SequenceEqual(_layout.Ids);
        _layout = layout;
        if (!sameMonitors)
        {
            Log.Info($"Monitors changed: now {layout.Monitors.Count}.");
            _applier.MonitorsChanged(layout);
            var changes = _pool.SetMonitors(layout.Ids);
            if (!IsIdle)
            {
                Apply(changes);
                var cost = _applier.LastCost;
                if (changes.Relocations.Count > 0 && cost.PutBack > 0)
                {
                    Log.Info($"Back with their monitor, where they were before it went away: {cost.PutBack} windows ({cost.Unminimized} minimized by Windows, restored).");
                }

                if (changes.Relocations.Count > 0 && cost.NotPutBack.Count > 0)
                {
                    Log.Info("Back with their desktop, moved from where they were: " + string.Join(" | ", cost.NotPutBack.Select(n => $"{WindowInspector.GetTitle((nint)n.Window.Handle)} ({n.Why})")) + ".");
                }
            }

            RememberShownDesktops();
        }

        return true;
    }

    private void Reconcile(ReconcileMode mode)
    {
        // Windows rearranges monitors in several steps and moves windows around on its own while it does. Acting on any
        // intermediate state would put windows in the wrong place or reassign them, so wait until the displays settle.
        if (_displaysSettling)
        {
            return;
        }

        if (!_layout.MatchesCurrentDisplays())
        {
            BeginDisplaySettling();
            return;
        }

        // An incomplete observation would make the pool forget the missing windows, so never reconcile with one.
        IReadOnlyList<ObservedWindow> observed = ObserveWindows();
        if (_inspector.SawUnknownMonitor)
        {
            BeginDisplaySettling();
            return;
        }

        // A swap's windows are moved after the switch: until then each is seen where it is going, or the pool would take
        // it for the user moving it to the monitor it is leaving (design §12).
        observed = _applier.AsLanded(observed);

        // Shortly after a display change, windows on the "wrong" monitor were moved by Windows, not the user.
        if (DateTime.UtcNow < _holdUntil)
        {
            mode = ReconcileMode.Hold;
        }
        else
        {
            // Where windows are while the displays are settled, so a monitor that goes away and comes back gets its
            // windows back there (design §4).
            _applier.NotePlacements(observed, _layout);
        }

        LogTaskbarMoves(_applier.ObserveTaskbar(observed));
        WindowId? foreground = WindowInspector.TryGetId(WindowInspector.ForegroundWindow, out var id) ? id : null;
        // A window brought to the front through its taskbar button is the user's choice, not an app ping-ponging.
        var blocked = BlockedActivations();
        blocked.RemoveWhere(_applier.IsSummoned);
        var restore = NextRestoreStep(observed, mode, foreground, blocked);

        // Its switch slides like a shortcut's: unlike a window that shows itself, it isn't on screen yet (design §6.2).
        var before = observed.Any(w => _applier.IsSummoned(w.Id)) ? _pool.GetDesktops() : null;
        var changes = _pool.Reconcile(observed, mode, foreground, blocked, restore);
        var slideFrom = changes.ActivatedBy is { } summoned && _applier.IsSummoned(summoned) ? before : null;
        if (changes.ActivatedBy is { } activated && !_applier.IsSummoned(activated))
        {
            TrackActivation(activated);
        }

        foreach (var notFollowed in changes.Hide.Where(_applier.IsSummoned))
        {
            Log.Info($"Not following {WindowInspector.GetTitle((nint)notFollowed.Handle)} to its desktop ({mode}); hidden again.");
        }

        Apply(changes, slideFrom);
        FinishRestoreStep(restore);
        LogOwnedChanges(_applier.ReconcileOwned());
        var handles = observed.Select(w => w.Id.Handle).ToHashSet();
        if (changes == PoolChanges.None && (_overviewStale || !handles.SetEquals(_knownHandles)))
        {
            RefreshOverview(); // A window opened, closed, was minimized, restored or resized while the overview or the settings window is up.
        }

        _overviewStale = false;

        _knownHandles = handles;
        ShowElevatedForegroundTipOnce(WindowInspector.ForegroundWindow);
        ShowElevatedTipOnce();
    }

    /// <summary>Applies a pool operation's changes to real windows, with its indicators and, from a shortcut, its slide.</summary>
    /// <param name="changes">The changes.</param>
    /// <param name="slideFrom">
    /// The desktops before the operation, when its switch should slide (design §6.2); <see langword="null"/> otherwise.
    /// </param>
    private void Apply(PoolChanges changes, IReadOnlyList<DesktopInfo>? slideFrom = null)
    {
        if (changes == PoolChanges.None)
        {
            return;
        }

        var slides = PlanSlides(slideFrom);
        var wholeScreen = slides.Count == 0 ? FullScreenSwitch.None : FullScreenMonitors(changes);
        // A change that hides, shows and moves no window (an indicator alone, such as "no desktop that way" at the end
        // of the row, or focus) leaves a running slide alone: taking its pictures away mid-slide made the real desktop
        // jump into view.
        var carriedOn = slides.Count == 0 && !changes.HasWindowChanges
            ? []
            : CarryOnSlides(slides, wholeScreen, DescribeForSlide(changes, slides.Count > 0));
        var pending = CaptureOutgoingDesktops(
            changes,
            [.. slides.Where(s => !(SlideArea(s.Monitor, wholeScreen) is { } area && carriedOn.Contains(area)))],
            wholeScreen);
        try
        {
            _slideAnimator?.FinishReplaced(); // A slide replaced by one the other way stayed until it was covered.
            if (_overview?.IsOnScreen == true)
            {
                _overview.PrepareForSwitch(changes.Hide); // Leaving tiles show their windows' pictures, not blank frames.
            }

            _ui ??= SynchronizationContext.Current;
            _switchTiming?.Switching = Stopwatch.GetTimestamp();
            TurnOffTransitionsForSlide(changes);
            _switchTiming?.Applying = Stopwatch.GetTimestamp();
            var indicators = _applier.Apply(changes, _layout);
            NoteTaskbarMoving();
            if (_applier.LastCost.ShownFirst.Count > 0)
            {
                Log.Info($"Taskbar order: kept in place, shown before the hides: {Titles(_applier.LastCost.ShownFirst)}.");
            }
            _switchTiming?.Applied = Stopwatch.GetTimestamp();
            _switchTiming?.Apply = _applier.LastCost;
            StartSlides(changes); // The switch is done underneath; the slide is cosmetic from here on.
            NoteSwitchApplied(changes);
            RememberShownDesktops();

            // In the overview the result is visible already; only say why something didn't happen.
            _indicators.Show(IsOverviewOpen ? indicators.Where(i => i.Kind is IndicatorKind.NotAllowed or IndicatorKind.NotAvailable) : indicators, _layout, _pool.GetDesktops());
            HideIndicatorsFromSlideCapture();
            CutPendingPictures(pending);
        }
        finally
        {
            foreach (var item in pending)
            {
                item.Image.Dispose();
            }
        }

        _applier.SaveJournal(); // The windows shown again come off the file once the switch is done.
        RefreshOverview(changes);
    }

    /// <summary>A switch's windows that stay on screen have all moved to their new monitor: the log says how (design §12).</summary>
    private void OnMovesCompleted(MovesResult result)
    {
        NoteTaskbarMoving(); // Their buttons arrive on the other taskbar.
        int slowest = result.EachMs.Count == 0 ? -1 : result.EachMs.Select((ms, i) => (ms, i)).MaxBy(x => x.ms).i;
        Log.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"Moved after the switch: {result.InOrder.Count} windows in taskbar order, the last {result.LandedMs:0} ms after the switch (each took {string.Join(", ", result.EachMs.Select(ms => ms.ToString("0", CultureInfo.InvariantCulture)))} ms{(slowest >= 0 ? $"; slowest {WindowInspector.GetTitle((nint)result.InOrder[slowest].Handle)}" : string.Empty)}){(result.WaitedMs > 0 ? $"; waited {result.WaitedMs:0} ms for earlier moves" : string.Empty)}{(result.Failed > 0 ? $"; {result.Failed} refused" : string.Empty)}{(result.Cancelled > 0 ? $"; {result.Cancelled} dropped (displays changed or paused)" : string.Empty)}."));
    }

    /// <summary>
    /// A switch's last window has shown (design §9): its windows come off the journal, and the log says how it went
    /// (design §12).
    /// </summary>
    private void OnShowsCompleted(ShowSequenceResult result)
    {
        _applier.ForgetShown();
        CheckTaskbarsLater(result.InTaskbarOrder);
        if (result.Windows > 1 || result.Focus is not null)
        {
            Log.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"Shown in taskbar order: {result.Windows} windows, the last {result.LandedMs:0} ms after the switch (each seen shown at {string.Join(", ", result.EachLandedMs.Select(ms => ms.ToString("0", CultureInfo.InvariantCulture)))} ms; the next asked for on a window shown {result.AskedOnEvent} times, on the timer {result.AskedOnTimer}){(result.WaitedOut > 0 ? $"; {result.WaitedOut} took over {ChangeApplier.ShowStepLimit.TotalMilliseconds:0} ms, so the next went ahead" : string.Empty)}{(result.Focus is { } focus ? $"; focus {focus.ToString().ToLowerInvariant()} once its show was asked for" : string.Empty)}: {Titles(result.InTaskbarOrder)}."));
        }
    }

    /// <summary>Logs the windows that went to the end of the taskbar's order, and why (design §9).</summary>
    private static void LogTaskbarMoves(IReadOnlyList<TaskbarMove> moves)
    {
        foreach (var group in moves.GroupBy(m => m.Reason))
        {
            string why = group.Key switch
            {
                TaskbarMoveReason.New => "new",
                TaskbarMoveReason.ShownByItsApp => "shown by its app",
                _ => "moved to another monitor",
            };
            Log.Info($"Taskbar order: to the end ({why}): {Titles(group.Select(m => m.Window))}.");
        }
    }

    /// <summary>The windows' titles, for the log: "a | b | c".</summary>
    private static void LogOwnedChanges(OwnedWindowChanges changes)
    {
        if (changes.Hide.Count > 0)
        {
            Log.Info($"Owned windows on screen while their owner is hidden; hidden with it: {Titles(changes.Hide)}.");
        }

        if (changes.Show.Count > 0)
        {
            Log.Info($"Owned windows whose owner came back without them; shown: {Titles(changes.Show)}.");
        }

        if (changes.LeftAlone.Count > 0)
        {
            Log.Info($"Owned windows their app keeps showing while their owner is hidden; left on screen: {Titles(changes.LeftAlone)}.");
        }
    }

    private static string Titles(IEnumerable<WindowId> windows) =>
        string.Join(" | ", windows.Select(w => WindowInspector.GetTitle((nint)w.Handle) is { Length: > 0 } title ? title : $"#{w.Handle:X}"));

    private List<ObservedWindow> ObserveWindows() =>
        [
            .. _inspector.Observe(_layout, _applier.WindowsToObserve())
                .Select(w => w.IsVisible && _applier.IsHidePending(w.Id) ? w with { IsVisible = false } // Our own hide, still in flight.
                    : !w.IsVisible && _applier.IsShowPending(w.Id) ? w with { IsVisible = true } // Our own show, still in flight.
                    : w),
        ];

    private PoolChanges OnFocusedWindow(Func<WindowId, PoolChanges> operation) =>
        WindowInspector.TryGetId(WindowInspector.ForegroundWindow, out var window) ? OnWindow(window, () => operation(window)) : PoolChanges.None;

    private PoolChanges TogglePinFocusedWindow()
    {
        nint handle = WindowInspector.ForegroundWindow;
        return WindowInspector.TryGetId(handle, out var window) && _layout.MonitorOf(handle) is { } monitor
            ? OnWindow(window, () => _pool.TogglePin(window, monitor.Id))
            : PoolChanges.None;
    }

    /// <summary>
    /// Stops following a window that keeps showing itself right after being hidden, so two desktops can't
    /// ping-pong. It is hidden normally instead, for a minute.
    /// </summary>
    private void TrackActivation(WindowId window)
    {
        var now = DateTime.UtcNow;
        if (!_recentActivations.TryGetValue(window, out var times))
        {
            times = [];
            _recentActivations[window] = times;
        }

        times.RemoveAll(t => now - t > ActivationWindow);
        times.Add(now);
        if (times.Count >= ActivationLimit)
        {
            _activationBlockedUntil[window] = now + ActivationCooldown;
            times.Clear();
            Log.Info($"Window {window.Handle:X} keeps showing itself; not following it for {ActivationCooldown.TotalSeconds:0} s.");
        }
    }

    private HashSet<WindowId> BlockedActivations()
    {
        var now = DateTime.UtcNow;
        foreach (var expired in _activationBlockedUntil.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
        {
            _activationBlockedUntil.Remove(expired);
        }

        return [.. _activationBlockedUntil.Keys];
    }

    /// <summary>
    /// The first time an app running as administrator comes to the front, says on screen why shortcuts stop working
    /// (Windows doesn't pass the keys typed into it to Deskswap) and how to change that (design §6.4). Once per run;
    /// on screen rather than as a notification, which Windows may silence.
    /// </summary>
    private void ShowElevatedForegroundTipOnce(nint window)
    {
        if (_elevatedForegroundTipShown || IsOverviewOpen || !WindowInspector.TryGetId(window, out var id) || !_inspector.IsElevated(id))
        {
            return;
        }

        _elevatedForegroundTipShown = true;
        _elevatedTipShown = true; // This message says what that one does too.
        string app = WindowInspector.GetTitle(window);
        Log.Info($"An app running as administrator is in front ({WindowInspector.GetClassName(window)}); Windows doesn't pass its keys to Deskswap's shortcuts.");
        _indicators.ShowNotice(
            _layout.MonitorOf(window) ?? _layout.Primary,
            Strings.ElevatedInFrontTitle(string.IsNullOrWhiteSpace(app) ? Strings.ElevatedAppFallback : app),
            Strings.ElevatedInFrontDetail,
            ElevatedNoticeMs);
    }

    private void ShowElevatedTipOnce()
    {
        if (!_elevatedTipShown && _inspector.ElevatedWindowsSkipped > 0)
        {
            _elevatedTipShown = true;
            Log.Info($"{_inspector.ElevatedWindowsSkipped} windows belong to apps running as administrator; leaving them visible.");
            Notify?.Invoke(this, Strings.NotifyElevated);
        }
    }

    /// <summary>Runs an operation; on any failure, logs it, shows every window and pauses (design §8.6).</summary>
    private void Guard(Action operation)
    {
        try
        {
            operation();
        }
#pragma warning disable CA1031 // Any failure must end with all windows visible, whatever its type.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            FailSafe(ex);
        }
    }

    /// <summary>Logs a failure, shows every window and pauses (design §8.6).</summary>
    private void FailSafe(Exception ex)
    {
        Log.Error("Operation failed; showing all windows and pausing.", ex);
        FinishSlides("an error");
        try
        {
            _applier.ShowAll();
        }
#pragma warning disable CA1031 // Last resort: the watchdog and the next start will recover from the journal.
        catch (Exception showAllError)
#pragma warning restore CA1031
        {
            Log.Error("Showing all windows failed too.", showAllError);
        }

        if (!IsPaused)
        {
            IsPaused = true;
            PausedChanged?.Invoke(this, EventArgs.Empty);
        }

        Notify?.Invoke(this, Strings.NotifyError);
    }
}

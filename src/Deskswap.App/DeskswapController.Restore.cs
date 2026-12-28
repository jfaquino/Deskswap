using System.Globalization;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Putting windows back on their desktops after a reboot (design §5.3, m4-plan §2.1.3). <see cref="LayoutRestore"/>
/// decides; this feeds it what is on screen in every reconcile and logs how it went.
/// </summary>
internal sealed partial class DeskswapController
{
    /// <summary>How soon to look again while a restore waits for something no window event announces.</summary>
    private const int RestoreCheckMs = 500;

    /// <summary>
    /// How often the mouse buttons and Enter are read while a restore needs them (<see cref="LayoutRestore.WantsPresses"/>:
    /// about two minutes after signing in). A click is held longer than this. Reading them costs microseconds and holds up
    /// nobody, unlike a mouse hook, which every movement of the mouse would wait for.
    /// </summary>
    private const int PressReadMs = 30;

    private readonly System.Windows.Forms.Timer _restoreTimer = new() { Interval = RestoreCheckMs };
    private readonly System.Windows.Forms.Timer _pressTimer = new() { Interval = PressReadMs };

    /// <summary>The restore going on, or <see langword="null"/>.</summary>
    private LayoutRestore? _restore;

    /// <summary>Tells which presses can open an app. Created with the first restore.</summary>
    private PressTracker? _presses;

    /// <summary>The time since Windows started: unlike the time of day, nothing corrects it just after a boot.</summary>
    private static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);

    private void StartRestore(PoolSnapshot? saved)
    {
        if (saved is null)
        {
            return;
        }

        if (_session.IsSameSession(saved.TakenIn))
        {
            Log.Info("Restore: not needed, the layout is from this same sign-in.");
            return;
        }

        _restore = LayoutRestore.Start(saved, _session, _settings, Uptime);
        if (_restore is null)
        {
            Log.Info(_settings.RestoreWindows
                ? "Restore: the layout is from another sign-in, but no window in it can be recognized."
                : "Restore: the layout is from another sign-in, but putting windows back is off in Settings.");
            return;
        }

        FollowPresses();
        Log.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"Restore: the layout is from another sign-in; putting {_restore.Total} windows back as their apps open them, for {_settings.RestorePeriod.TotalSeconds:0} s."));
    }

    /// <summary>Decides what the restore does in a reconcile, and adds the windows it must not follow to the blocked ones.</summary>
    private RestoreStep? NextRestoreStep(IReadOnlyList<ObservedWindow> observed, ReconcileMode mode, WindowId? foreground, HashSet<WindowId> blocked)
    {
        if (_restore is null)
        {
            return null;
        }

        if (!_settings.RestoreWindows)
        {
            Log.Info("Restore: turned off in Settings.");
            EndRestore();
            return null;
        }

        var now = Uptime;

        // New and renamed windows are read now, not at the next save: what they are decides where they go.
        _fingerprints.Refresh(observed.Select(w => w.Id).ToHashSet());
        var step = _restore.Next(
            observed,
            w => (_fingerprints.Get(w) ?? new WindowFingerprint(null, null, null, null), _applier.AppIds.IsSettled(w)),
            _pool,
            mode,
            foreground,
            now);
        blocked.UnionWith(_restore.NotToFollow(now));
        return step;
    }

    /// <summary>After a reconcile: logs what the restore did in it, looks again soon if it waits, and ends it when it is over.</summary>
    private void FinishRestoreStep(RestoreStep? step)
    {
        if (_restore is null)
        {
            return;
        }

        foreach (var placement in step?.Placements ?? [])
        {
            Log.Info($"Restore: {Titles([placement.Window])} → {DescribePlace(placement)}.");
        }

        if (step?.Launch is { } launch)
        {
            Log.Info($"Restore: {Titles([launch.Window])} was just opened ({launch.DescribeReason()}); its monitor follows it to its desktop.");
        }

        var now = Uptime;
        if (_restore.TakeReport(now) is { } summary)
        {
            Log.Info(summary.Describe(_restore.CountWaitingForMonitor(_pool)));
        }

        if (_restore.IsFinished)
        {
            Log.Info("Restore: finished; new windows stay where they open.");
            EndRestore();
            return;
        }

        _restoreTimer.Enabled = _restore.IsWaiting(now);
        FollowPresses();
    }

    private string DescribePlace(RestorePlacement placement)
    {
        string where = _pool.IsPinned(placement.Window) ? "pinned"
            : _pool.TryGetDesktopOf(placement.Window, out var desktop)
                ? $"desktop {_pool.GetNumber(desktop)}{(_pool.GetMonitorShowing(desktop) is null ? " (hidden)" : string.Empty)}"
            : "gone";
        return placement.Entry is { } entry ? $"{where}, as \"{entry.Fingerprint.Title}\"" : $"{where}, where it opened: another window fits better";
    }

    private void OnRestoreTick()
    {
        _restoreTimer.Stop(); // The reconcile starts it again if there is still something to wait for.
        if (!IsIdle)
        {
            Guard(() => Reconcile(ReconcileMode.FollowActivation));
        }
    }

    private void EndRestore()
    {
        _restore = null;
        _restoreTimer.Stop();
        _pressTimer.Stop();
    }

    /// <summary>Exiting while windows may still come back: the log says how far the restore got.</summary>
    private void LogRestoreCutShort()
    {
        if (_restore is not null && Uptime < _restore.PeriodEndsAt)
        {
            Log.Info($"Restore cut short. {_restore.Summarize().Describe(_restore.CountWaitingForMonitor(_pool))}");
        }
    }

    /// <summary>Whether a window's new title may change where the restore puts it.</summary>
    private bool MayChangeRestore(nint window) => _restore?.FollowsTitle(window, Uptime) == true;

    /// <summary>Reads clicks and Enter while the restore needs them, and not otherwise.</summary>
    private void FollowPresses()
    {
        bool wanted = _restore?.WantsPresses(Uptime) == true;
        if (wanted && !_pressTimer.Enabled)
        {
            // What was pressed before now or is still held, such as Enter after the password to sign in, opened nothing.
            var (click, enter) = UserInput.ReadPresses();
            _presses ??= new PressTracker((window, inFront) =>
                WindowInspector.DescribePressed((nint)window, (nint)inFront, _applier.WindowsToObserve()));
            _presses.Start(click, enter);
        }

        _pressTimer.Enabled = wanted;
    }

    private void OnPressTick()
    {
        if (_restore is null || _presses is null)
        {
            return;
        }

        var (click, enter) = UserInput.ReadPresses();
        var now = Uptime;
        foreach (var press in _presses.Read(click, enter, WindowInspector.WindowUnderCursor(), WindowInspector.ForegroundWindow, now))
        {
            WindowId? clickedOn = press.ClickedOn is { } window && WindowInspector.TryGetId((nint)window, out var id) ? id : null;
            _restore.NotePress(clickedOn, press.Launch, press.IsHeld, now);
        }
    }

    /// <summary>The overview button was clicked: that press is used, also if it hasn't been read yet.</summary>
    private void NoteOverviewPressForRestore()
    {
        if (_pressTimer.Enabled)
        {
            OnPressTick();
        }

        _restore?.NotePressWasForOverview();
    }

    private void NoteForegroundForRestore(nint window)
    {
        if (_restore is not null && WindowInspector.TryGetId(window, out var id))
        {
            _restore.NoteForeground(id, Uptime);
        }
    }

    /// <summary>The user switched desktops: an app they opened before isn't followed any more.</summary>
    private void NoteSwitchedForRestore(PoolChanges changes)
    {
        if (changes.Indicators.Any(i => i.Kind is IndicatorKind.Switched or IndicatorKind.Added or IndicatorKind.Removed))
        {
            _restore?.NoteUserSwitched();
        }
    }

    /// <summary>Runs the user's own operation on a window: if it changes anything, the restore leaves that window alone.</summary>
    private PoolChanges OnWindow(WindowId window, Func<PoolChanges> operation)
    {
        var before = PlaceOf(window);
        var changes = operation();
        if (PlaceOf(window) != before)
        {
            _restore?.NoteUserAction(window);
        }

        return changes;

        (bool Pinned, DesktopId Desktop) PlaceOf(WindowId w) => (_pool.IsPinned(w), _pool.TryGetDesktopOf(w, out var desktop) ? desktop : default);
    }

    /// <summary>Removes a desktop; saved windows that haven't come back go where its windows went.</summary>
    private PoolChanges RemoveFromPool(DesktopId desktop, MonitorId target)
    {
        var showing = _pool.GetMonitorShowing(desktop) ?? target;
        int count = _pool.DesktopCount;
        var changes = _pool.RemoveDesktop(_pool.GetNumber(desktop), target);
        if (_pool.DesktopCount < count)
        {
            _restore?.NoteDesktopRemoved(desktop, _pool.GetShownDesktop(showing));
        }

        return changes;
    }
}

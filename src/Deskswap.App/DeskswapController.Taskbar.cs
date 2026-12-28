using System.Diagnostics;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Learning the taskbars' order (design §9): after the user presses a taskbar, it is read in the background and the
/// order its buttons show, drags included, is what the next switches put back. After each switch it is read once more
/// to check, in the log, that the buttons came back as intended.
/// </summary>
internal sealed partial class DeskswapController
{
    /// <summary>How long after a press the taskbar is read: Explorer shows a dragged order about 40 ms after release.</summary>
    private static readonly TimeSpan TaskbarReadDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>How long buttons may still be moving after Deskswap hid or showed windows (Explorer animates them in).</summary>
    private static readonly TimeSpan TaskbarSettleTime = TimeSpan.FromMilliseconds(600);

    /// <summary>How long after a switch's last show its taskbar is read to check it.</summary>
    private static readonly TimeSpan TaskbarCheckDelay = TimeSpan.FromMilliseconds(700);

    private const int TaskbarReadAttempts = 3;

    /// <summary>Reads that found no app button although windows were visible, in a row: the taskbar's tree changed.</summary>
    private const int TaskbarEmptyReadLimit = 3;

    private readonly TaskbarReader? _taskbarReader = Environment.GetEnvironmentVariable("DESKSWAP_TASKBAR_READER") == "off" ? null : new TaskbarReader();
    private long _taskbarSettledAt;
    private nint _foregroundTaskbar;
    private int _emptyTaskbarReads;
    private bool _taskbarReaderOff;

    /// <summary>Starts following the taskbars: learns their order once they have settled after startup.</summary>
    private void StartTaskbarLearning()
    {
        if (_taskbarReader is null)
        {
            Log.Info("Taskbar order: not read (DESKSWAP_TASKBAR_READER=off); the order buttons appeared in is kept.");
            return;
        }

        _ui ??= SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _taskbarReader.Completed += (_, reading) => _ui?.Post(_ => Guard(() => OnTaskbarRead(reading)), null);
        NoteTaskbarMoving();
        foreach (var taskbar in TaskbarReader.FindTaskbars())
        {
            _taskbarReader.Request(taskbar, TaskbarSettleTime, TaskbarReadPurpose.Learn);
        }
    }

    /// <summary>Deskswap hid or showed windows: their buttons are moving for a moment, and must not be learned.</summary>
    private void NoteTaskbarMoving() => _taskbarSettledAt = Stopwatch.GetTimestamp() + (long)(TaskbarSettleTime.TotalSeconds * Stopwatch.Frequency);

    /// <summary>Follows presses on the taskbars, and the foreground leaving one (a press the capture event missed).</summary>
    private void OnTaskbarEvent(WindowEvent e)
    {
        if (_taskbarReader is null || _taskbarReaderOff)
        {
            return;
        }

        if (e.Kind == WindowEventKind.TaskbarPressed)
        {
            _taskbarReader.Request(e.Window, TaskbarReadDelay, TaskbarReadPurpose.Learn);
        }
        else if (e.Kind == WindowEventKind.Foreground)
        {
            nint taskbar = TaskbarReader.TaskbarOf(e.Window);
            if (_foregroundTaskbar != 0 && taskbar != _foregroundTaskbar)
            {
                _taskbarReader.Request(_foregroundTaskbar, TaskbarReadDelay, TaskbarReadPurpose.Learn);
            }

            _foregroundTaskbar = taskbar;
        }
    }

    /// <summary>A switch's shows are done: its taskbars are read once they settle, to check them (for the log).</summary>
    private void CheckTaskbarsLater(IReadOnlyList<WindowId> shown)
    {
        NoteTaskbarMoving();
        if (_taskbarReader is null || _taskbarReaderOff || shown.Count < 2)
        {
            return;
        }

        var monitors = shown.Select(w => _layout.MonitorOf((nint)w.Handle)?.Id).OfType<MonitorId>().ToHashSet();
        foreach (var taskbar in TaskbarReader.FindTaskbars().Where(t => _layout.MonitorOf(t) is { } m && monitors.Contains(m.Id)))
        {
            _taskbarReader.Request(taskbar, TaskbarCheckDelay, TaskbarReadPurpose.Check);
        }
    }

    private void OnTaskbarRead(TaskbarReading reading)
    {
        if (_taskbarReaderOff || IsIdle || _taskbarReader is null)
        {
            return;
        }

        if (reading.Error is { } error)
        {
            Log.Info($"Taskbar order: could not read a taskbar: {error}.");
            return;
        }

        reading = reading with { Buttons = TaskbarButtons.WithoutOwn(reading.Buttons) };

        // Buttons still moving after a switch would teach Deskswap a half-done order: wait until they settle.
        long settledAt = _taskbarSettledAt;
        if (reading.Purpose == TaskbarReadPurpose.Learn && (_applier.IsShowing || reading.StartedAt < settledAt))
        {
            if (reading.Attempt + 1 < TaskbarReadAttempts)
            {
                var wait = TimeSpan.FromSeconds(Math.Max(0, settledAt - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency);
                _taskbarReader.Request(reading.Taskbar, wait + TaskbarReadDelay, TaskbarReadPurpose.Learn, reading.Attempt + 1);
            }

            return;
        }

        if (_layout.MonitorOf(reading.Taskbar) is not { } monitor)
        {
            return;
        }

        var observed = ObserveWindows();
        _applier.RetainAppIds(observed.Select(w => w.Id).ToHashSet());
        var visible = observed.Where(w => w.IsVisible && w.Monitor == monitor.Id).Select(w => w.Id).ToList();
        var inOrder = _applier.TaskbarOrderOf(visible);
        var windows = inOrder.Select(w => new TaskbarWindow(w, _applier.AppIdOf(w), WindowInspector.GetTitle((nint)w.Handle))).ToList();
        var hiddenApps = observed.Where(w => !w.IsVisible).Select(w => _applier.AppIdOf(w.Id)).OfType<string>();
        var arranged = TaskbarButtons.Arrange(reading.Buttons, windows, hiddenApps);
        if (!NoteTaskbarFound(reading, visible.Count, monitor))
        {
            return;
        }

        if (reading.Purpose == TaskbarReadPurpose.Check)
        {
            LogTaskbarCheck(monitor, inOrder, arranged, windows);
        }
        else if (_applier.LearnTaskbar(arranged.LeftToRight))
        {
            Log.Info($"Taskbar order learned on {monitor.DeviceName} ({reading.Ms:0} ms to read): {Titles(arranged.LeftToRight)}"
                + (arranged.WithoutButton.Count > 0 ? $"; no button found for: {Titles(arranged.WithoutButton)}" : string.Empty)
                + (arranged.ByTarget.Count > 0 ? $"; matched by executable: {string.Join(", ", arranged.ByTarget)}" : string.Empty)
                + (arranged.ByElimination is { } app ? $"; matched by elimination: {app}" : string.Empty) + ".");
        }
    }

    /// <summary>Turns the reader off for this run if the taskbars keep showing no app buttons (Windows changed them).</summary>
    /// <returns><see langword="true"/> if the reading can be used.</returns>
    private bool NoteTaskbarFound(TaskbarReading reading, int visibleWindows, DisplayMonitor monitor)
    {
        if (reading.Buttons.Count > 0 || visibleWindows == 0)
        {
            _emptyTaskbarReads = 0;
            return reading.Buttons.Count > 0;
        }

        if (++_emptyTaskbarReads >= TaskbarEmptyReadLimit)
        {
            _taskbarReaderOff = true;
            Log.Info($"Taskbar order: the taskbar on {monitor.DeviceName} showed no app buttons {TaskbarEmptyReadLimit} times with windows open; reading the taskbars is off until Deskswap restarts, and the order buttons appeared in is kept.");
        }

        return false;
    }

    /// <summary>
    /// Logs whether a switch put the buttons back in the intended order: apps, left to right. Windows no button was found
    /// for can't be checked, and the line says so.
    /// </summary>
    private static void LogTaskbarCheck(DisplayMonitor monitor, IReadOnlyList<WindowId> intended, TaskbarArrangement read, List<TaskbarWindow> windows)
    {
        var appOf = windows.ToDictionary(w => w.Id, w => w.AppId ?? $"#{w.Id.Handle:X}");
        var placed = read.LeftToRight.ToHashSet();
        var expected = intended.Where(placed.Contains).Select(w => appOf[w]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var got = read.LeftToRight.Select(w => appOf[w]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string notChecked = read.WithoutButton.Count > 0 ? $"; not checked, no button found for: {Titles(read.WithoutButton)}" : string.Empty;
        if (placed.Count == 0 && read.WithoutButton.Count > 0)
        {
            Log.Info($"Taskbar order check on {monitor.DeviceName}: nothing checked, no button found for: {Titles(read.WithoutButton)}.");
            return;
        }

        if (expected.SequenceEqual(got, StringComparer.OrdinalIgnoreCase))
        {
            Log.Info($"Taskbar order check on {monitor.DeviceName}: as expected{notChecked}.");
            return;
        }

        string Apps(IEnumerable<WindowId> order) =>
            string.Join(" | ", order.Where(placed.Contains).DistinctBy(w => appOf[w], StringComparer.OrdinalIgnoreCase).Select(w => WindowInspector.GetTitle((nint)w.Handle)));
        Log.Info($"Taskbar order check on {monitor.DeviceName}: expected {Apps(intended)}; got {Apps(read.LeftToRight)}{notChecked}.");
    }
}

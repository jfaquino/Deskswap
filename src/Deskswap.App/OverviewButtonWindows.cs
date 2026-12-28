using System.Diagnostics;
using Deskswap.App.Resources;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Keeps the overview button on the taskbar while its setting is on (design §6.5): one window that is only a button, or
/// one per taskbar when each shows just its own monitor's windows. Use from the UI thread only.
/// </summary>
/// <param name="clicked">The button was clicked. Called outside the message that said so.</param>
internal sealed class OverviewButtonWindows(Action clicked) : IDisposable
{
    private readonly Dictionary<MonitorId, OverviewButtonWindow> _windows = [];
    private bool _failed;

    /// <summary>
    /// Adds, moves or removes buttons to match the setting, the monitors and Windows' taskbar settings. Call when any of
    /// them changed, and now and then: nothing says when the taskbar's settings change. Does nothing if all is as it was.
    /// </summary>
    /// <param name="on">Whether there should be a button.</param>
    /// <param name="layout">The current monitors.</param>
    public void Update(bool on, MonitorLayout layout)
    {
        if (!on && _windows.Count == 0)
        {
            return;
        }

        var wanted = on ? Places(layout) : [];
        foreach (var (monitor, window) in _windows.ToList())
        {
            if (!wanted.Any(m => m.Id == monitor && m.Bounds == window.Screen))
            {
                window.Dispose();
                _windows.Remove(monitor);
            }
        }

        bool failed = false;
        foreach (var monitor in wanted)
        {
            if (!_windows.TryGetValue(monitor.Id, out var window))
            {
                _windows.Add(monitor.Id, window = new OverviewButtonWindow(monitor.Bounds, clicked));
                Log.Info($"Overview button: added on {monitor.DeviceName}.");
            }

            failed |= !window.EnsureAdded();
        }

        if (failed && !_failed)
        {
            Log.Info("Overview button: a taskbar doesn't take it yet; trying again until it does.");
        }

        _failed = failed;

        if (!on)
        {
            Log.Info("Overview button: removed.");
        }
    }

    public void Dispose()
    {
        foreach (var window in _windows.Values)
        {
            window.Dispose();
        }

        _windows.Clear();
    }

    private List<DisplayMonitor> Places(MonitorLayout layout)
    {
        var withTaskbar = TaskbarReader.FindTaskbars().Select(t => layout.MonitorOf(t)?.Id).OfType<MonitorId>().ToList();
        if (withTaskbar.Count == 0 && _windows.Count > 0)
        {
            // Explorer is restarting: the buttons stay where they were, and are added again when it says it is back.
            return [.. layout.Monitors.Where(m => _windows.ContainsKey(m.Id))];
        }

        var ids = OverviewButton.MonitorsFor(TaskbarTab.ShowsOwnWindowsOnly, withTaskbar, layout.Primary.Id);
        return [.. layout.Monitors.Where(m => ids.Contains(m.Id))];
    }

    /// <summary>A window that is only a taskbar button: always minimized, it never opens.</summary>
    private sealed class OverviewButtonWindow : NativeWindow, IDisposable
    {
        /// <summary>A click says so twice, a millisecond apart, in either order.</summary>
        private static readonly TimeSpan SameClick = TimeSpan.FromMilliseconds(300);

        /// <summary>How long to wait after the window came to the front for the click itself, which sometimes never comes.</summary>
        private const int ClickWaitMs = 60;

        private readonly Action _clicked;
        private readonly Icon _large;
        private readonly Icon _small;
        private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        private readonly System.Windows.Forms.Timer _activated = new() { Interval = ClickWaitMs };
        private long _clickedAt;
        private bool _isAdded;
        private bool _isDisposed;

        public OverviewButtonWindow(ScreenRect screen, Action clicked)
        {
            Screen = screen;
            _clicked = clicked;
            CreateHandle(new CreateParams
            {
                Caption = Strings.OverviewButtonName,
                Style = TaskbarTab.Style,
                ExStyle = TaskbarTab.ExtendedStyle,
                X = screen.Left,
                Y = screen.Top,
                Width = screen.Width / 2,
                Height = screen.Height / 2,
            });

            double scale = TaskbarTab.ScaleOf(Handle);
            _large = OverviewButtonIcon.Load((int)Math.Round(32 * scale));
            _small = OverviewButtonIcon.Load((int)Math.Round(16 * scale));
            TaskbarTab.SetIcons(Handle, _large.Handle, _small.Handle);
            string executable = Environment.ProcessPath ?? Application.ExecutablePath;
            var relaunch = new TaskbarRelaunch($"\"{executable}\" {OverviewRequest.Switch}", Strings.OverviewButtonName, $"{OverviewButtonIcon.FilePath},0");
            if (!TaskbarIdentity.Set(Handle, OverviewButton.AppId, relaunch))
            {
                Log.Info("Overview button: Windows refused its identity, so it may join another Deskswap button.");
            }

            if (Elevation.IsElevated && !TrayIconCheck.AllowTaskbarCreated(Handle))
            {
                Log.Info("Overview button: running as administrator, it won't come back if Explorer restarts.");
            }

            _activated.Tick += (_, _) => OnOnlyActivated();
            TaskbarTab.ShowMinimized(Handle, screen);
        }

        /// <summary>Gets the bounds of the monitor it was put on.</summary>
        public ScreenRect Screen { get; }

        /// <summary>Adds the button to the taskbar if it isn't there.</summary>
        /// <returns><see langword="false"/> if there is no taskbar to take it.</returns>
        public bool EnsureAdded() => _isAdded || (_isAdded = TaskbarTab.Add(Handle));

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _activated.Dispose();
            TaskbarTab.Remove(Handle);
            TaskbarIdentity.Clear(Handle);
            DestroyHandle();
            _large.Dispose();
            _small.Dispose();
        }

        protected override void WndProc(ref Message m)
        {
            TaskbarTab.KeepOffScreen(Handle, m.Msg, m.LParam);
            switch (TaskbarTab.Read(m.Msg, m.WParam, m.LParam))
            {
                case TaskbarTabSignal.Clicked:
                    Click();
                    m.Result = 0;
                    break;
                case TaskbarTabSignal.OpenAsked:
                    m.Result = 0; // It has nothing to show.
                    break;
                case TaskbarTabSignal.CloseAsked:
                    m.Result = 0; // "Close window" in its menu: the setting takes the button away, not this.
                    break;
                case TaskbarTabSignal.Activated:
                    _activated.Stop();
                    _activated.Start();
                    base.WndProc(ref m);
                    break;
                case TaskbarTabSignal.TaskbarCreated:
                    _isAdded = false;
                    Post(() =>
                    {
                        bool added = EnsureAdded();
                        Log.Info($"Overview button: there is a new taskbar; {(added ? "added again" : "it doesn't take the button yet")}.");
                    });
                    base.WndProc(ref m);
                    break;
                default:
                    base.WndProc(ref m);
                    break;
            }
        }

        /// <summary>It came to the front and no click followed: a click, if the mouse is on a taskbar.</summary>
        private void OnOnlyActivated()
        {
            _activated.Stop();
            if (TaskbarReader.TaskbarOf(WindowInspector.WindowUnderCursor()) != 0)
            {
                Click();
            }
        }

        private void Click()
        {
            if (_clickedAt != 0 && Stopwatch.GetElapsedTime(_clickedAt) < SameClick)
            {
                return;
            }

            _clickedAt = Stopwatch.GetTimestamp();
            Post(_clicked);
        }

        // Explorer waits for the answer to its message, so nothing is done inside it.
        private void Post(Action action) => _ui.Post(
            _ =>
            {
                if (!_isDisposed)
                {
                    action();
                }
            },
            null);
    }
}

/// <summary>
/// The overview button's icon: a screen with three desktops above two windows, as the overview looks
/// (docs/design-language.md §2). Its own dark screen makes it show on light and dark taskbars alike.
/// </summary>
internal static class OverviewButtonIcon
{
    /// <summary>Gets the icon's file next to the program: a pinned button shows it while Deskswap isn't running.</summary>
    public static string FilePath { get; } = Path.Combine(AppContext.BaseDirectory, "Overview.ico");

    /// <summary>Loads the icon at a size.</summary>
    /// <param name="size">The width and height, in pixels.</param>
    /// <returns>The icon.</returns>
    public static Icon Load(int size)
    {
        using var stream = typeof(OverviewButtonIcon).Assembly.GetManifestResourceStream("Overview.ico")
            ?? throw new InvalidOperationException("The overview button's icon is missing from the program.");
        return new Icon(stream, size, size);
    }
}

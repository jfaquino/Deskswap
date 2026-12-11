using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Overview;

namespace Deskswap.CaptureBench;

/// <summary>
/// The overview's cross-slide (overview-ux.md §7, "Switch desktop (in overview, staying open)") as the app drives it,
/// with Deskswap's own <see cref="OverviewHost"/> and test windows of this process standing in for the desktops'
/// windows: opened on every monitor, then switched back and forth on one monitor n times the way a shortcut does it
/// (pictures under the previews, the switch's hides and shows, the new state), and the overview's own frame-timing
/// lines collected. Never takes the keyboard focus; touches no window but its own.
/// </summary>
internal static partial class OverviewBench
{
    public static void Run(MonitorLayout layout, int n)
    {
        var thread = new Thread(() => RunOnUi(layout, n)) { Name = "Overview bench UI" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    private static void RunOnUi(MonitorLayout layout, int n)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await RunAll(layout, n);
            }
            finally
            {
                dispatcher.InvokeShutdown();
            }
        });
        Dispatcher.Run();
    }

    private static async Task RunAll(MonitorLayout layout, int n)
    {
        int perDesktop = int.TryParse(Environment.GetEnvironmentVariable("DESKSWAP_BENCH_WINDOWS"), out int w) ? w : 2;
        string? only = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_MONITOR");
        var targets = layout.Monitors
            .Where((m, i) => only is null || only == i.ToString(CultureInfo.InvariantCulture))
            .ToList();
        foreach (var target in targets)
        {
            var bench = new Bench(layout, target, perDesktop);
            try
            {
                await bench.Run(n);
            }
            finally
            {
                bench.Dispose();
            }
        }
    }

    [GeneratedRegex(@"(\d+) frames in (\d+) ms, typical ([\d.]+) ms, worst ([\d.]+) ms, (\d+) late; work avg ([\d.]+) ms, max ([\d.]+) ms")]
    private static partial Regex TimingLine();

    /// <summary>One monitor switched back and forth under the open overview.</summary>
    private sealed class Bench : IDisposable
    {
        /// <summary>Tiles without pictures (icons instead), so the cross-slide doesn't watch the windows draw.</summary>
        private static readonly bool NoTilePictures = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_NOPICTURES") == "1";

        private static readonly int Trace = int.TryParse(Environment.GetEnvironmentVariable("DESKSWAP_BENCH_TRACE"), out int t) ? t : 0;

        /// <summary>How many times the shown desktop is removed after the switches (each a cross-slide of its own).</summary>
        private static readonly int Removals = int.TryParse(Environment.GetEnvironmentVariable("DESKSWAP_BENCH_REMOVALS"), out int r) ? r : 6;

        private static readonly uint[] Colors = [0x2060C0, 0x20A060, 0xC06020, 0x8030A0, 0xA0A020, 0x20A0A0, 0xC02060, 0x606060];

        private readonly MonitorLayout _layout;
        private readonly DisplayMonitor _target;
        private readonly List<Desk> _desks = [];

        /// <summary>
        /// The test windows' own thread, as other apps' windows have theirs: what the overview asks of them (a picture,
        /// a show or hide) never runs on its own UI thread.
        /// </summary>
        private readonly Dispatcher _windowThread = StartWindowThread();
        private readonly Dictionary<MonitorId, Desk> _shown = [];
        /// <summary>The desktop the monitor under test shows first, and comes back to between the others.</summary>
        private readonly Desk _home;

        /// <summary>A desktop with as many windows as the others, for the monitor under test.</summary>
        private readonly Desk _spare;

        /// <summary>A desktop with no windows, for the monitor under test: every other trip away goes there.</summary>
        private readonly Desk _empty;

        private int _trips;
        private readonly IReadOnlyDictionary<MonitorId, Wallpaper> _wallpapers;
        private readonly List<string> _lines = [];
        private readonly List<double> _queues = [];

        public Bench(MonitorLayout layout, DisplayMonitor target, int perDesktop)
        {
            _layout = layout;
            _target = target;
            _wallpapers = Wallpapers.Read(layout);
            int color = 0;
            int number = 1;
            foreach (var monitor in layout.Monitors)
            {
                var desk = new Desk(new DesktopId(Guid.NewGuid()), number++, monitor);
                _desks.Add(desk);
                _shown[monitor.Id] = desk;
            }

            _home = _shown[target.Id];
            _spare = new Desk(new DesktopId(Guid.NewGuid()), number++, target);
            _desks.Add(_spare);
            _empty = new Desk(new DesktopId(Guid.NewGuid()), number, target); // No windows: only the leaving tiles move.
            _desks.Add(_empty);
            foreach (var desk in _desks.Where(d => d == _spare || _shown[d.Monitor.Id] == d))
            {
                for (int i = 0; i < perDesktop; i++)
                {
                    var work = desk.Monitor.WorkArea;
                    int width = work.Width / 2;
                    int height = work.Height / 2;
                    int x = work.Left + 60 + (i * 140 % Math.Max(1, work.Width - width - 120));
                    int y = work.Top + 60 + (i * 90 % Math.Max(1, work.Height - height - 120));
                    var bounds = ScreenRect.FromSize(x, y, width, height);
                    uint rgb = Colors[color++ % Colors.Length];
                    var window = _windowThread.Invoke(() => new TestWindow(bounds, rgb, TestWindowKind.Plain, hiddenFromCapture: false));
                    if (WindowInspector.TryGetId(window.Handle, out var id))
                    {
                        desk.Windows.Add((id, window));
                    }
                }
            }
        }

        public async Task Run(int n)
        {
            ScreenCapture.WaitForCompositor();
            foreach (var desk in _desks)
            {
                foreach (var (id, _) in desk.Windows)
                {
                    desk.Images[id] = ScreenCapture.CaptureWindow((nint)id.Handle, 640);
                }
            }

            foreach (var (_, window) in _spare.Windows)
            {
                window.SetVisible(false);
            }

            var host = new OverviewHost(new NoActions(), new OverviewText("No windows", "New desktop", "Rename", "Remove", "Can't remove", "Move to", "Pin", "Unpin", "Shown on {0}", "Left", "Right", "Maximum"));
            host.Measured += (_, line) => _lines.Add(line);
            host.Failed += (_, ex) => Console.WriteLine($"  Overview failed: {ex}");
            var state = State();
            host.Prewarm(state.Monitors, state);
            await Task.Delay(500);
            ScreenCapture.WaitForCompositor();
            var backdrops = new Dictionary<MonitorId, PixelImage>();
            foreach (var monitor in _layout.Monitors)
            {
                if (ScreenCapture.Capture(monitor.Bounds, 960) is { } backdrop)
                {
                    backdrops[monitor.Id] = backdrop;
                }
            }

            host.Open(state, backdrops, new MonitorId("none")); // No monitor takes the keyboard.
            await Task.Delay(1000);
            _lines.Clear();
            for (int i = 0; i < n; i++)
            {
                long pressed = Stopwatch.GetTimestamp();
                var done = new TaskCompletionSource();
                void Switch()
                {
                    _queues.Add(Stopwatch.GetElapsedTime(pressed).TotalMilliseconds);
                    SwitchOnce(host);
                    done.SetResult();
                }

                if (!host.AfterPicturesUnderPreviews(Switch))
                {
                    Switch();
                }

                await done.Task;
                await Settle(i < Trace ? $"switch {i}" : null);
            }

            var switches = _lines.ToList();
            var removals = await RemoveAndRestore(host, Removals);

            // Again with the strip expanded, as when its close button is clicked: the removed card closes up, and the
            // cards may change size.
            ExpandStrip(host);
            await Task.Delay(500);
            var expanded = await RemoveAndRestore(host, Removals);
            host.Close(animate: false);
            await Task.Delay(300);
            host.Dispose();
            _lines.Clear();
            _lines.AddRange(switches);
            Report(n);
            Summarize($"removing the shown desktop, strip collapsed ({Removals} times)", removals);
            Summarize($"removing the shown desktop, strip expanded ({Removals} times)", expanded);
        }

        /// <summary>
        /// Expands the strip of the monitor under test as moving the keyboard to it does (Tab): the bench never moves the
        /// pointer. Through reflection, the overview's windows being internal to it.
        /// </summary>
        private void ExpandStrip(OverviewHost host)
        {
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            if (typeof(OverviewHost).GetField("_windows", Private)?.GetValue(host) is System.Collections.IDictionary windows
                && windows[_target.Id] is { } window)
            {
                window.GetType().GetMethod("ToggleStripFocus")?.Invoke(window, null);
            }
            else
            {
                Console.WriteLine("    Could not expand the strip.");
            }
        }

        /// <summary>
        /// Removes the desktop the monitor under test shows, with the overview open, as its close button does: its windows
        /// merge into the next desktop, which the monitor shows from then on (a cross-slide with windows that stay on
        /// screen). Then puts it back and goes to it again, for the next time.
        /// </summary>
        /// <returns>The cross-slide lines of the removals.</returns>
        private async Task<List<string>> RemoveAndRestore(OverviewHost host, int times)
        {
            var lines = new List<string>();
            for (int i = 0; i < times; i++)
            {
                if (_shown[_target.Id] != _home)
                {
                    SwitchTo(host, _home);
                    await Settle(null);
                }

                int index = _desks.IndexOf(_home);
                var merged = _home.Windows.ToList();
                var showing = _spare.Windows.Select(w => w.Id).ToList();
                _lines.Clear();
                _desks.Remove(_home);
                Renumber();
                _spare.Windows.InsertRange(0, merged);
                foreach (var id in showing)
                {
                    _spare.Windows.First(w => w.Id == id).Window.SetVisible(true);
                }

                _shown[_target.Id] = _spare;
                host.Update(State(), [], showing);
                await Settle(i < Trace ? $"removal {i}" : null);
                lines.AddRange(_lines.Where(l => l.StartsWith("Overview cross-slide", StringComparison.Ordinal)));
                if (Environment.GetEnvironmentVariable("DESKSWAP_BENCH_VERBOSE") == "1")
                {
                    foreach (var line in _lines)
                    {
                        Console.WriteLine($"    (removal) {line}");
                    }
                }

                // Back as it was: the removed desktop again, its windows on it, the spare one showing.
                _spare.Windows.RemoveRange(0, merged.Count);
                _desks.Insert(index, _home);
                Renumber();
            }

            return lines;
        }

        /// <summary>Waits for a switch's motions to end, printing every <c>Rendering</c> gap if asked.</summary>
        /// <param name="trace">What to call the switch in the trace; <see langword="null"/> for no trace.</param>
        private static async Task Settle(string? trace)
        {
            var frames = new List<(double At, double RenderingMs)>();
            long switched = Stopwatch.GetTimestamp();
            void OnRendering(object? sender, EventArgs e) =>
                frames.Add((Stopwatch.GetElapsedTime(switched).TotalMilliseconds, ((System.Windows.Media.RenderingEventArgs)e).RenderingTime.TotalMilliseconds));
            if (trace is not null)
            {
                System.Windows.Media.CompositionTarget.Rendering += OnRendering;
            }

            await Task.Delay(900);
            if (trace is not null)
            {
                System.Windows.Media.CompositionTarget.Rendering -= OnRendering;
                Console.WriteLine($"    Frames after {trace} (ms after the switch / gap / rendering time gap):");
                var text = new System.Text.StringBuilder("     ");
                for (int k = 1; k < frames.Count; k++)
                {
                    text.Append(CultureInfo.InvariantCulture, $" {frames[k].At:0}/{frames[k].At - frames[k - 1].At:0.0}/{frames[k].RenderingMs - frames[k - 1].RenderingMs:0.0}");
                }

                Console.WriteLine(text);
            }
        }

        private void Renumber()
        {
            for (int i = 0; i < _desks.Count; i++)
            {
                _desks[i].Number = i + 1;
            }
        }

        private void SwitchTo(OverviewHost host, Desk to)
        {
            var from = _shown[_target.Id];
            var hiding = from.Windows.Select(w => w.Id).ToList();
            host.PrepareForSwitch(hiding);
            foreach (var (_, window) in from.Windows)
            {
                window.SetVisible(false);
            }

            foreach (var (_, window) in to.Windows)
            {
                window.SetVisible(true);
            }

            _shown[_target.Id] = to;
            host.Update(State(), hiding, [.. to.Windows.Select(w => w.Id)]);
        }

        public void Dispose()
        {
            _windowThread.Invoke(() =>
            {
                foreach (var desk in _desks)
                {
                    foreach (var (_, window) in desk.Windows)
                    {
                        window.Dispose();
                    }
                }
            });
            _windowThread.InvokeShutdown();
        }

        private static Dispatcher StartWindowThread()
        {
            Dispatcher? dispatcher = null;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            })
            { IsBackground = true, Name = "Overview bench test windows" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
            return dispatcher!;
        }

        private void SwitchOnce(OverviewHost host)
        {
            var from = _shown[_target.Id];
            SwitchTo(host, from != _home ? _home : _trips++ % 2 == 0 ? _spare : _empty);
        }

        private OverviewState State()
        {
            var monitors = _layout.Monitors
                .Select(m => new OverviewMonitor(m.Id, m.Bounds, m.WorkArea, _shown[m.Id].Id, m.Bounds.Left < 0 ? "Left" : "Right", _wallpapers.GetValueOrDefault(m.Id)))
                .ToList();
            var desktops = _desks.Select(d => new OverviewDesktop(
                d.Id,
                d.Number,
                $"Desktop {d.Number}",
                _shown.FirstOrDefault(s => s.Value == d).Key is { Value: not null } shownOn ? shownOn : null,
                d.Monitor.Id,
                [.. d.Windows.Select(w => new DesktopWindowPreview(w.Id, Relative(w.Id, d.Monitor), d.Images.GetValueOrDefault(w.Id), 0))]))
                .ToList();
            var windows = _shown.Values
                .SelectMany(d => d.Windows.Select(w => (Desk: d, w.Id)))
                .Where(w => WindowInspector.TryGetLayoutBounds((nint)w.Id.Handle, _layout.Primary, out _))
                .Select(w =>
                {
                    WindowInspector.TryGetLayoutBounds((nint)w.Id.Handle, _layout.Primary, out var bounds);
                    return new OverviewWindow(w.Id, w.Desk.Monitor.Id, bounds, $"Test window {w.Id.Handle:X}", IsMinimized: false, IsPinned: false, 0, Image: NoTilePictures ? null : w.Desk.Images.GetValueOrDefault(w.Id));
                })
                .ToList();
            return new OverviewState(monitors, desktops, windows, CanAddDesktop: true, CanRemoveDesktop: true);
        }

        private static ScreenRect Relative(WindowId id, DisplayMonitor monitor) =>
            WindowInspector.TryGetFrame((nint)id.Handle, out var frame, out _) ? frame.Offset(-monitor.Bounds.Left, -monitor.Bounds.Top) : default;

        private void Report(int n)
        {
            Console.WriteLine($"  Cross-slides on {_target.DeviceName}{(_target.IsPrimary ? " (primary)" : string.Empty)}, {_home.Windows.Count} windows a desktop, {n} switches (every other trip away to an empty desktop):");
            var slides = _lines.Where(l => l.StartsWith("Overview cross-slide", StringComparison.Ordinal)).ToList();
            if (Environment.GetEnvironmentVariable("DESKSWAP_BENCH_VERBOSE") == "1")
            {
                foreach (var line in _lines)
                {
                    Console.WriteLine($"    {line}");
                }
            }

            // The line names how many windows the desktop arrived at has: none only for the empty one.
            Summarize("to windows", [.. slides.Where(l => !l.Contains("(0 windows)", StringComparison.Ordinal))]);
            Summarize("to empty", [.. slides.Where(l => l.Contains("(0 windows)", StringComparison.Ordinal))]);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    Key to switch {Median(_queues):0.0} ms (median)."));
        }

        private static void Summarize(string what, List<string> slides)
        {
            int frames = 0, late = 0;
            var worst = new List<double>();
            var typical = new List<double>();
            foreach (var line in slides)
            {
                if (TimingLine().Match(line) is { Success: true } match)
                {
                    frames += int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    typical.Add(double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
                    worst.Add(double.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture));
                    late += int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture);
                }
            }

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    {what}: {slides.Count} cross-slides, {frames} frames, {late} late ({(frames == 0 ? 0 : 100.0 * late / frames):0}%); typical gap {Median(typical):0.0} ms, worst gap median {Median(worst):0.0} ms (max {(worst.Count == 0 ? 0 : worst.Max()):0.0}); most late in one {(slides.Count == 0 ? 0 : slides.Max(LateIn))}."));
        }

        private static int LateIn(string line) =>
            TimingLine().Match(line) is { Success: true } match ? int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture) : 0;

        private static double Median(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt(values.Count / 2);
    }

    private sealed class Desk(DesktopId id, int number, DisplayMonitor monitor)
    {
        public DesktopId Id { get; } = id;

        public int Number { get; set; } = number;

        public DisplayMonitor Monitor { get; } = monitor;

        public List<(WindowId Id, TestWindow Window)> Windows { get; } = [];

        public Dictionary<WindowId, PixelImage?> Images { get; } = [];
    }

    private sealed class NoActions : IOverviewActions
    {
        public void ChooseWindow(WindowId window)
        {
        }

        public void ShowDesktop(MonitorId monitor, DesktopId desktop, bool close)
        {
        }

        public void MoveWindow(WindowId window, DesktopId desktop)
        {
        }

        public void MoveDesktop(DesktopId desktop, int number)
        {
        }

        public void MoveWindowToNewDesktop(WindowId window, MonitorId monitor)
        {
        }

        public void AddDesktop(MonitorId monitor)
        {
        }

        public void RemoveDesktop(DesktopId desktop, MonitorId monitor)
        {
        }

        public void RenameDesktop(DesktopId desktop, string? name)
        {
        }

        public void TogglePin(WindowId window, MonitorId monitor)
        {
        }

        public void Dismiss()
        {
        }
    }
}

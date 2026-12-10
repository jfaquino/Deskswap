using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Deskswap.Core;
using Deskswap.Platform;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;

namespace Deskswap.CaptureBench;

/// <summary>
/// How evenly WPF draws an animation moved from <c>CompositionTarget.Rendering</c>, as the overview's are
/// (overview-ux.md §9), on each monitor: a band like the overview's window on every monitor, one of them (or all)
/// animating a block across it for 300 ms, again and again. Reports the UI thread's frames (gaps between
/// <c>Rendering</c> events of new frames) and, through Desktop Duplication, the gaps between updates of each animated
/// monitor's picture: a rough check only, since the updates of a 59.94 Hz monitor came every 8.4 ms, so they aren't
/// its refreshes.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows8.0")]
internal static class PaceBench
{
    private const double SlideMs = 300;
    private const double PauseMs = 250;

    public static void Run(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        var thread = new Thread(() => RunOnUi(monitors, n)) { Name = "Pace bench UI" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    private static void RunOnUi(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await RunAll(monitors, n);
            }
            finally
            {
                dispatcher.InvokeShutdown();
            }
        });
        Dispatcher.Run();
    }

    private static async Task RunAll(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        var bands = monitors.Select(m => new Band(m)).ToList();
        foreach (var band in bands)
        {
            Console.WriteLine($"  {band.Monitor.DeviceName}{(band.Monitor.IsPrimary ? " (primary)" : string.Empty)}: {band.RefreshHz:0.00} Hz");
        }

        await Task.Delay(500);
        Console.WriteLine($"  {n} slides of {SlideMs:0} ms each. UI thread: frames, typical and worst gap, late (> 1.5x typical); picture of each animated monitor (Desktop Duplication): the same, and gaps of 1.5 refreshes or more.");
        var scenarios = new List<(string Name, Func<Band, bool> Animated, bool OwnRate)>();
        foreach (var band in bands)
        {
            scenarios.Add(($"{band.Monitor.DeviceName} only", b => b == band, false));
        }

        scenarios.Add(("all", _ => true, false));
        scenarios.Add(("nothing moves (Rendering handled, nothing for WPF to draw)", _ => false, false));
        foreach (var band in bands.Where(b => b.RefreshHz < bands.Max(x => x.RefreshHz) - 1))
        {
            scenarios.Add(($"{band.Monitor.DeviceName} only, moved at its own rate", b => b == band, true));
            scenarios.Add(("all, each moved at its own rate", _ => true, true));
        }

        foreach (var (name, animated, ownRate) in scenarios)
        {
            await RunScenario(name, bands.Where(animated).ToList(), ownRate, n);
        }

        foreach (var band in bands)
        {
            band.Close();
        }
    }

    private static async Task RunScenario(string name, List<Band> animated, bool ownRate, int n)
    {
        var uiGaps = new List<double>();
        var films = animated.Select(b => new Film(b.Monitor)).ToList();
        foreach (var film in films)
        {
            film.Start();
        }

        await Task.Delay(300);
        var slides = new List<(long Start, long End)>();
        for (int i = 0; i < n; i++)
        {
            var done = new TaskCompletionSource();
            long start = 0;
            long last = 0;
            TimeSpan lastTime = TimeSpan.MinValue;
            foreach (var band in animated)
            {
                band.LastMove = 0;
            }

            void OnRendering(object? sender, EventArgs e)
            {
                var time = ((RenderingEventArgs)e).RenderingTime;
                if (time == lastTime)
                {
                    return; // Raised again for the same frame.
                }

                lastTime = time;
                long now = Stopwatch.GetTimestamp();
                if (start == 0)
                {
                    start = now;
                }
                else
                {
                    uiGaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                }

                last = now;
                double t = Math.Clamp(Stopwatch.GetElapsedTime(start, now).TotalMilliseconds / SlideMs, 0, 1);
                double eased = 1 - Math.Pow(1 - t, 3);
                foreach (var band in animated)
                {
                    // At its own rate: moved only once a refresh of its monitor has passed since the last move, so WPF
                    // draws it no more often than its screen can show it.
                    if (ownRate && t < 1 && band.LastMove != 0
                        && Stopwatch.GetElapsedTime(band.LastMove, now).TotalMilliseconds < (1000 / band.RefreshHz) - 4)
                    {
                        continue;
                    }

                    band.LastMove = now;
                    band.Move(eased);
                }

                if (t >= 1)
                {
                    CompositionTarget.Rendering -= OnRendering;
                    done.SetResult();
                }
            }

            CompositionTarget.Rendering += OnRendering;
            await done.Task;
            slides.Add((start, last));
            await Task.Delay((int)PauseMs);
            foreach (var band in animated)
            {
                band.Move(0);
            }

            await Task.Delay(100);
        }

        foreach (var film in films)
        {
            film.Stop();
        }

        Console.WriteLine($"  {name}:");
        Console.WriteLine($"    UI thread: {Summary(uiGaps, 0)}");
        for (int i = 0; i < films.Count; i++)
        {
            var presents = films[i].Presents;
            var gaps = new List<double>();
            foreach (var (start, end) in slides)
            {
                var inSlide = presents.Where(p => p >= start && p <= end).ToList();
                for (int k = 1; k < inSlide.Count; k++)
                {
                    gaps.Add((inSlide[k] - inSlide[k - 1]) * 1000.0 / Stopwatch.Frequency);
                }
            }

            Console.WriteLine($"    Screen of {animated[i].Monitor.DeviceName}: {Summary(gaps, 1000 / animated[i].RefreshHz)}");
            films[i].Dispose();
        }
    }

    private static string Summary(List<double> gaps, double refreshMs)
    {
        if (gaps.Count == 0)
        {
            return "no frames";
        }

        var sorted = gaps.Order().ToList();
        double typical = sorted[sorted.Count / 2];
        int late = gaps.Count(g => g > typical * 1.5);
        string text = string.Create(CultureInfo.InvariantCulture, $"{gaps.Count} gaps, typical {typical:0.0} ms, p90 {sorted[(int)(sorted.Count * 0.9)]:0.0}, worst {sorted[^1]:0.0}, {late} late ({100.0 * late / gaps.Count:0}%)");
        if (refreshMs > 0)
        {
            int twice = gaps.Count(g => g >= refreshMs * 1.5);
            text += string.Create(CultureInfo.InvariantCulture, $"; {twice} shown twice or more ({100.0 * twice / gaps.Count:0}%)");
        }

        return text;
    }

    /// <summary>A window like the overview's on one monitor, at the bottom of its work area, with a block to move.</summary>
    private sealed class Band
    {
        private readonly Window _window;
        private readonly TranslateTransform _offset = new();
        private readonly double _travel;

        public Band(DisplayMonitor monitor)
        {
            Monitor = monitor;
            RefreshHz = ReadRefreshHz(monitor.DeviceName);
            var block = new Rectangle { Width = 200, Height = 160, Fill = Brushes.OrangeRed, RenderTransform = _offset };
            var canvas = new Canvas { Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)) };
            Canvas.SetLeft(block, 20);
            Canvas.SetTop(block, 20);
            canvas.Children.Add(block);
            _window = new Window
            {
                Title = "Deskswap pace bench",
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                Content = canvas,
            };
            var hwnd = new WindowInteropHelper(_window).EnsureHandle();
            WindowStyling.MakeToolWindow(hwnd);
            var work = monitor.WorkArea;
            var bounds = ScreenRect.FromSize(work.Left + 100, work.Bottom - 300, Math.Min(1200, work.Width - 200), 200);
            WindowStyling.PlaceTopmost(hwnd, bounds);
            _window.Show();
            WindowStyling.PlaceTopmost(hwnd, bounds);
            double dpiScale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
            _travel = (bounds.Width / dpiScale) - 240;
        }

        public DisplayMonitor Monitor { get; }

        public double RefreshHz { get; }

        public long LastMove { get; set; }

        public void Move(double fraction) => _offset.X = _travel * fraction;

        public void Close() => _window.Close();

        private static unsafe double ReadRefreshHz(string device)
        {
            var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
            return PInvoke.EnumDisplaySettings(device, ENUM_DISPLAY_SETTINGS_MODE.ENUM_CURRENT_SETTINGS, ref mode) && mode.dmDisplayFrequency > 1
                ? mode.dmDisplayFrequency == 59 ? 59.94 : mode.dmDisplayFrequency
                : 60;
        }
    }

    /// <summary>
    /// Records when a monitor's picture changed, on a thread of its own, through Desktop Duplication (made on that
    /// thread: a duplication made on the STA thread can't be used from another).
    /// </summary>
    private sealed class Film(DisplayMonitor monitor) : IDisposable
    {
        private readonly List<long> _presents = [];
        private Thread? _thread;
        private volatile bool _stop;

        public IReadOnlyList<long> Presents
        {
            get
            {
                lock (_presents)
                {
                    return [.. _presents];
                }
            }
        }

        public void Start()
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                using var duplication = Duplication.Create(monitor.Bounds);
                ready.Set();
                while (!_stop && duplication is not null)
                {
                    long present = duplication.NextPresent(50);
                    if (present != 0)
                    {
                        lock (_presents)
                        {
                            _presents.Add(present);
                        }
                    }
                }
            })
            { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Pace bench film" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
            ready.Wait();
        }

        public void Stop()
        {
            _stop = true;
            _thread?.Join();
        }

        public void Dispose() => Stop();
    }
}

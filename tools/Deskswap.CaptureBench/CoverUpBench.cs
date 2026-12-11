using System.Globalization;
using System.Runtime.InteropServices;
using Deskswap.Core;
using Deskswap.Platform;
using Windows.Win32;

namespace Deskswap.CaptureBench;

/// <summary>
/// Whether the screen shows the desktop between a slide's cover going up and the switch under it (design §6.2): the
/// cover is painted and made opaque, and the switch hides the old desktop's windows right after, without waiting for
/// the cover to reach the screen. A magenta window stands for the wallpaper, a blue one above it for the old desktop's
/// window; the cover (red, seen by captures here, unlike a real one) goes up and the blue window is hidden at once.
/// Desktop Duplication films every frame: magenta inside the area is the wallpaper showing.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows8.0")]
internal static unsafe class CoverUpBench
{
    private const uint Red = 0xC00000;
    private const uint Blue = 0x0000FF;
    private const uint Magenta = 0xFF00FF;

    private static readonly List<double> s_showMs = [];

    public static void Run(DisplayMonitor monitor, int n)
    {
        var work = monitor.WorkArea;
        var area = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_FULL") == "1"
            ? work
            : new ScreenRect(work.Left + 160, work.Top + 300, work.Right - 160, work.Top + 420);
        using var duplication = Duplication.Create(monitor.Bounds);
        if (duplication is null)
        {
            Console.WriteLine("  No Desktop Duplication; skipped.");
            return;
        }

        using var wallpaper = new TestWindow(area, Red, TestWindowKind.Plain, hiddenFromCapture: false);
        TestWindow.Pump();
        _ = PInvoke.DwmFlush();
        _ = PInvoke.DwmFlush();
        using var red = ScreenImage.Capture(area)!;
        wallpaper.Recolor(Magenta);
        using var window = new TestWindow(area, Blue, TestWindowKind.Plain, hiddenFromCapture: false);
        TestWindow.Pump();
        _ = PInvoke.DwmFlush();

        string[] idles = (Environment.GetEnvironmentVariable("DESKSWAP_BENCH_IDLE") ?? "0.2,3,15").Split(',');
        Console.WriteLine($"  Area {area.Width}x{area.Height}, {n} switches each. Frames showing the wallpaper (magenta) between the cover going up and the window hidden under it; switches with any.");
        int[] waits = [.. (Environment.GetEnvironmentVariable("DESKSWAP_BENCH_FLUSHES") ?? "0,1").Split(',').Select(w => int.Parse(w, CultureInfo.InvariantCulture))];
        foreach (int flush in waits)
        {
            foreach (string idle in idles)
            {
                double idleSeconds = double.Parse(idle, CultureInfo.InvariantCulture);
                int frames = 0, switches = 0, late = 0;
                var waited = new List<double>();
                var onScreen = new List<double>();
                for (int i = 0; i < n; i++)
                {
                    var (wall, firstCover, waitMs, coverMs) = Switch(duplication, area, red, window, idleSeconds, flush);
                    onScreen.Add(coverMs);
                    frames += wall;
                    switches += wall > 0 ? 1 : 0;
                    late += firstCover;
                    waited.Add(waitMs);
                }

                waited.Sort();
                s_showMs.Sort();
                double showMedian = s_showMs[s_showMs.Count / 2];
                s_showMs.Clear();
                onScreen.Sort();

                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {(flush == 0 ? "switch at once" : $"waiting {flush} frames (DwmFlush)"),-28} idle {idleSeconds,5} s: wallpaper in {frames,3} frames, {switches,2} of {n} switches; frames still showing the old window before the cover: {late}; waited {waited[waited.Count / 2]:0.0} ms (min {waited[0]:0.0}, max {waited[^1]:0.0}); showing it took {showMedian:0.0} ms; cover presented {onScreen[onScreen.Count / 2]:0.0} ms after it went up (min {onScreen[0]:0.0}, max {onScreen[^1]:0.0}): {string.Join(' ', onScreen.Select(x => x.ToString("0", CultureInfo.InvariantCulture)))}"));
            }
        }
    }

    private static (int Wallpaper, int OldWindow, double WaitMs, double CoverMs) Switch(Duplication duplication, ScreenRect area, ScreenImage picture, TestWindow window, double idleSeconds, int flush)
    {
        window.SetVisible(true);
        TestWindow.Pump();
        _ = PInvoke.DwmFlush();
        Thread.Sleep(TimeSpan.FromSeconds(idleSeconds)); // Nothing changes on screen meanwhile.

        // As a switch does: the cover is made ahead, transparent, while the picture is taken (about 20 ms), then shown.
        bool perPixel = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_COVER") == "ulw";
        var cover = perPixel ? null : ScreenCover.Prepare(area)!;
        var layered = perPixel ? new TestWindow(area, Red, TestWindowKind.LayeredPending, hiddenFromCapture: false) : null;
        for (int i = 0; i < 20; i++)
        {
            ScreenCover.PumpMessages();
            Thread.Sleep(1);
        }

        var result = (0, 0, 0L);
        using var stop = new ManualResetEventSlim();
        using var filming = new ManualResetEventSlim();
        var film = new Thread(() => result = Film(duplication, area, stop, filming)) { IsBackground = true };
        film.Start();
        filming.Wait();
        long showing = System.Diagnostics.Stopwatch.GetTimestamp();
        if (layered is not null)
        {
            layered.ShowPerPixel(area, Red);
        }
        else
        {
            cover!.Show(picture);
        }

        long shown = System.Diagnostics.Stopwatch.GetTimestamp();
        s_showMs.Add((shown - showing) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        for (int i = 0; i < flush; i++)
        {
            _ = PInvoke.DwmFlush();
        }

        double waitMs = System.Diagnostics.Stopwatch.GetElapsedTime(shown).TotalMilliseconds;

        window.SetVisible(false); // The switch hides the old desktop's window; the new one isn't drawn yet.
        TestWindow.Pump();
        Thread.Sleep(150);
        stop.Set();
        film.Join();
        cover?.Dispose();
        layered?.Dispose();
        ScreenCover.PumpMessages();
        _ = PInvoke.DwmFlush();
        double coverMs = result.Item3 == 0 ? -1 : (result.Item3 - showing) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return (result.Item1, result.Item2, waitMs, coverMs);
    }

    /// <summary>Films the middle row until told to stop, from the first frame after it started.</summary>
    private static (int Wallpaper, int OldWindow, long CoverPresent) Film(Duplication duplication, ScreenRect area, ManualResetEventSlim stop, ManualResetEventSlim filming)
    {
        var row = new ScreenRect(area.Left, area.Top + (area.Height / 2), area.Right, area.Top + (area.Height / 2) + 1);
        uint* pixels = (uint*)NativeMemory.Alloc((nuint)(row.Width * 4));
        int wallpaper = 0, old = 0;
        bool covered = false;
        long coverPresent = 0;
        try
        {
            // Drain the frames from before (duplication keeps the last one), then start.
            while (duplication.Capture(row, pixels, 0, out bool fresh) && fresh)
            {
            }

            filming.Set();
            while (!stop.IsSet)
            {
                if (!duplication.Capture(row, pixels, 20, out bool fresh) || !fresh)
                {
                    continue;
                }

                bool magenta = false, blue = false, red = false;
                for (int x = 0; x < row.Width; x += 4)
                {
                    uint color = pixels[x] & 0xFFFFFF;
                    magenta |= Near(color, Magenta);
                    blue |= Near(color, Blue);
                    red |= Near(color, Red);
                }

                if (red && !covered)
                {
                    coverPresent = duplication.LastPresent;
                }

                covered |= red;
                wallpaper += magenta ? 1 : 0;
                old += !covered && blue ? 1 : 0;
            }
        }
        finally
        {
            NativeMemory.Free(pixels);
        }

        return (wallpaper, old, coverPresent);
    }

    private static bool Near(uint color, uint target) =>
        Math.Abs((int)(color >> 16) - (int)(target >> 16)) < 40
        && Math.Abs((int)((color >> 8) & 0xFF) - (int)((target >> 8) & 0xFF)) < 40
        && Math.Abs((int)(color & 0xFF) - (int)(target & 0xFF)) < 40;
}

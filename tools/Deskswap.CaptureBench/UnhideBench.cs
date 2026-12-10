using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.CaptureBench;

/// <summary>
/// What a window hidden for a while shows in its first frames once shown again (design §6.2, §13): the slide captures
/// the new desktop a couple of frames after its switch lands, and a Chromium window (WhatsApp is WebView2) may not have
/// drawn yet. Uses a window of its own: an Edge app window with its own profile, made a topmost tool window so Deskswap
/// leaves it alone. Hides it as Deskswap does, waits, shows it again with Windows' fade off, and captures it every
/// frame for a second, comparing each frame with a picture taken before it was hidden.
/// </summary>
internal static class UnhideBench
{
    private const string Title = "Deskswap unhide bench";

    /// <summary>How many frames to film after each show.</summary>
    private const int FilmMs = 1000;

    /// <summary>A frame within this mean difference (per channel, 0–255) of the picture before hiding counts as drawn.</summary>
    private const double MatchDifference = 6;

    /// <summary>The slide's wait for painting once a switch has landed (<c>PaintWait.PaintDelayMs</c>, and two frames).</summary>
    private const double SlidePaintDelayMs = 30;

    public static void Run(int n, string scratch)
    {
        string edge = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe");
        if (!File.Exists(edge))
        {
            Console.WriteLine("  Edge not found; skipped.");
            return;
        }

        var away = (Environment.GetEnvironmentVariable("DESKSWAP_BENCH_AWAY") ?? "1,10,60,180")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => double.Parse(s, CultureInfo.InvariantCulture))
            .ToList();
        Directory.CreateDirectory(scratch);
        string page = Path.Combine(scratch, "unhide.html");
        File.WriteAllText(page, Page);

        var monitor = MonitorLayout.Capture().Monitors[^1];
        var work = monitor.WorkArea;
        int width = 640;
        int height = 480;
        int left = work.Right - width - 40;
        int top = work.Bottom - height - 40;
        // DESKSWAP_BENCH_HOST: another test window instead of Edge, an exe taking "x y width height profile page"
        // (for example a WebView2 host, as WhatsApp is).
        string? host = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_HOST");
        using var browser = host is not null
            ? Process.Start(new ProcessStartInfo(host)
            {
                ArgumentList =
                {
                    left.ToString(CultureInfo.InvariantCulture),
                    top.ToString(CultureInfo.InvariantCulture),
                    width.ToString(CultureInfo.InvariantCulture),
                    height.ToString(CultureInfo.InvariantCulture),
                    Path.Combine(scratch, "host-profile"),
                    page,
                },
                UseShellExecute = false,
            })
            : Process.Start(new ProcessStartInfo(edge)
        {
            ArgumentList =
            {
                $"--user-data-dir={Path.Combine(scratch, "edge-profile")}",
                "--no-first-run",
                "--no-default-browser-check",
                $"--window-position={left},{top}",
                $"--window-size={width},{height}",
                $"--app={new Uri(page).AbsoluteUri}",
            },
            UseShellExecute = false,
        });
        try
        {
            nint window = FindWindow(TimeSpan.FromSeconds(20));
            if (window == 0)
            {
                Console.WriteLine("  The Edge window never appeared; skipped.");
                return;
            }

            // Left alone by Deskswap (a tool window isn't managed) and never covered by another window, so Chromium
            // never thinks it is occluded while it is on screen.
            WindowStyling.MakeToolWindow(window);
            Thread.Sleep(3000);
            if (!WindowInspector.TryGetFrame(window, out var frame, out _))
            {
                Console.WriteLine("  Could not read the window's frame; skipped.");
                return;
            }

            _ = WindowStyling.PlaceTopmost(window, frame);
            Thread.Sleep(1500);
            WindowInspector.TryGetFrame(window, out frame, out _);
            var area = new ScreenRect(frame.Left + 12, frame.Top + 48, frame.Right - 12, frame.Bottom - 12); // The page.
            var reference = ScreenCapture.Capture(area, area.Width);
            if (reference is null)
            {
                Console.WriteLine("  Could not capture the window; skipped.");
                return;
            }

            Save(reference, Path.Combine(scratch, "unhide-reference.png"));
            Console.WriteLine($"  Window {area.Width}x{area.Height} at {area.Left},{area.Top}. Frames saved under {scratch}.");
            Console.WriteLine("  away   visible  drawn   frames not drawn after visible (white, wallpaper-dark, other)   slide would capture at ~  and see");
            var id = new WindowId(window, 0, 0);
            int sample = 0;
            foreach (double seconds in away)
            {
                for (int i = 0; i < n; i++)
                {
                    sample++;
                    _ = WindowOperations.Hide(id);
                    Thread.Sleep(TimeSpan.FromSeconds(seconds));
                    var film = ShowAndFilm(id, window, area, reference);
                    Report(seconds, film, scratch, sample);
                    Thread.Sleep(500);
                }
            }
        }
        finally
        {
            try
            {
                browser?.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }
    }

    private static List<Frame> ShowAndFilm(WindowId id, nint window, ScreenRect area, PixelImage reference)
    {
        _ = WindowOperations.SetTransitionsDisabled(id, disabled: true); // As a sliding switch does.
        long shown = Stopwatch.GetTimestamp();
        _ = WindowOperations.Show(id);
        var frames = new List<Frame>();
        while (Stopwatch.GetElapsedTime(shown).TotalMilliseconds < FilmMs)
        {
            bool visible = WindowInspector.IsVisible(window);
            var image = ScreenCapture.Capture(area, area.Width);
            double at = Stopwatch.GetElapsedTime(shown).TotalMilliseconds;
            if (image is not null)
            {
                frames.Add(new Frame(at, visible, image, Compare(image, reference)));
            }

            ScreenCapture.WaitForCompositor();
        }

        _ = WindowOperations.SetTransitionsDisabled(id, disabled: false);
        return frames;
    }

    private static void Report(double seconds, List<Frame> frames, string scratch, int sample)
    {
        var visible = frames.FirstOrDefault(f => f.Visible);
        var drawn = frames.FirstOrDefault(f => f.Visible && f.Look.Difference <= MatchDifference);
        var notDrawn = frames.Where(f => f.Visible && (drawn is null || f.At < drawn.At)).ToList();
        int white = notDrawn.Count(f => f.Look.White >= 0.6);
        int dark = notDrawn.Count(f => f.Look.White < 0.6 && f.Look.Difference > MatchDifference && f.Look.Dark >= 0.6);
        int other = notDrawn.Count - white - dark;

        // The slide's rule (PaintWait): landed, then 2 frames and 30 ms.
        var slide = visible is null ? null : frames.Where(f => f.At >= visible.At + SlidePaintDelayMs).Skip(1).FirstOrDefault();
        string sees = slide is null ? "-" : slide.Look.Difference <= MatchDifference ? "drawn" : slide.Look.White >= 0.6 ? "WHITE" : $"NOT DRAWN (diff {slide.Look.Difference:0})";
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {seconds,4:0}s  {Ms(visible),7}  {Ms(drawn),6}   {notDrawn.Count,3} ({white}, {dark}, {other}){string.Empty,40}{Ms(slide),6}  {sees}"));
        if (notDrawn.Count > 0)
        {
            Save(notDrawn[0].Image, Path.Combine(scratch, $"unhide-{sample:00}-{seconds:0}s-first-not-drawn.png"));
        }
    }

    private static string Ms(Frame? frame) => frame is null ? "never" : frame.At.ToString("0", CultureInfo.InvariantCulture);

    private static Look Compare(PixelImage image, PixelImage reference)
    {
        long sum = 0;
        int samples = 0;
        int white = 0;
        int dark = 0;
        var a = image.Pixels;
        var b = reference.Pixels;
        for (int i = 0; i + 3 < a.Length && i + 3 < b.Length; i += 4 * 7)
        {
            sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
            samples++;
            if (a[i] > 235 && a[i + 1] > 235 && a[i + 2] > 235)
            {
                white++;
            }
            else if (a[i] + a[i + 1] + a[i + 2] < 60)
            {
                dark++;
            }
        }

        return samples == 0 ? new Look(255, 0, 0) : new Look(sum / (3.0 * samples), white / (double)samples, dark / (double)samples);
    }

    private static nint FindWindow(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            foreach (nint window in WindowInspector.EnumerateTopLevel())
            {
                if (WindowInspector.IsVisible(window) && WindowInspector.GetTitle(window) == Title)
                {
                    return window;
                }
            }

            Thread.Sleep(100);
        }

        return 0;
    }

    private static void Save(PixelImage image, string path)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgr32, null, image.Pixels, image.Stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private sealed record Frame(double At, bool Visible, PixelImage Image, Look Look);

    /// <summary>How a frame looks.</summary>
    /// <param name="Difference">Mean difference from the picture before hiding, per channel.</param>
    /// <param name="White">The share of near-white pixels.</param>
    /// <param name="Dark">The share of near-black pixels.</param>
    private sealed record Look(double Difference, double White, double Dark);

    private const string Page = """
        <!DOCTYPE html>
        <html><head><title>Deskswap unhide bench</title>
        <style>
          body { margin: 0; background: #1d2b3a; font: 28px Segoe UI, sans-serif; color: #f0c040; }
          .row { display: flex; height: 140px; }
          .row div { flex: 1; }
        </style></head>
        <body>
          <div class="row"><div style="background:#c0392b"></div><div style="background:#27ae60"></div><div style="background:#2980b9"></div></div>
          <p style="padding: 0 24px">A test window of Deskswap's CaptureBench. It is hidden and shown again to see what it draws first.</p>
          <div class="row"><div style="background:#8e44ad"></div><div style="background:#16a085"></div><div style="background:#d35400"></div></div>
        </body></html>
        """;
}

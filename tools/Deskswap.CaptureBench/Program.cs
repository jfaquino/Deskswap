using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Slide;
using Windows.Win32;

namespace Deskswap.CaptureBench;

/// <summary>
/// Measures what the slide animation costs before a switch (design §6.2, §12): capturing each monitor's work area
/// full size, and covering it with that picture. Run it with Deskswap closed or running; it never hides, moves or
/// focuses anyone's windows. The covers it puts up show exactly what is under them and go within milliseconds.
/// </summary>
/// <remarks>
/// <c>capture [n]</c>: each capture path n times per monitor. <c>slide [n]</c>: Deskswap's own pre-switch path
/// (pictures, then covers through the slide thread), for one monitor and for a swap. <c>check</c>: whether captures
/// include layered windows and leave out windows hidden from capture. <c>all [n]</c>: all three.
/// </remarks>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == StackBench.ChildMode)
        {
            StackBench.Child(int.Parse(args[1], CultureInfo.InvariantCulture), int.Parse(args[2], CultureInfo.InvariantCulture));
            return 0;
        }

        if (args.Length == 3 && args[0] == TaskbarBench.ChildMode)
        {
            TaskbarBench.Child(int.Parse(args[1], CultureInfo.InvariantCulture), int.Parse(args[2], CultureInfo.InvariantCulture));
            return 0;
        }

        string mode = args.Length > 0 ? args[0] : "all";
        int n = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 60;
        var monitors = MonitorLayout.Capture().Monitors;
        Console.WriteLine($"Deskswap capture benchmark: {monitors.Count} monitors, {n} runs each, {Environment.ProcessorCount} logical processors.");
        foreach (var monitor in monitors)
        {
            Console.WriteLine($"  {monitor.DeviceName}: bounds {monitor.Bounds.Width}x{monitor.Bounds.Height}, work area {monitor.WorkArea.Width}x{monitor.WorkArea.Height}");
        }

        Console.WriteLine();
        if (mode is "check" or "all")
        {
            Check(monitors[0].WorkArea);
        }

        if (mode is "capture" or "all")
        {
            Captures(monitors, n);
        }

        if (mode is "cards")
        {
            Cards(monitors, n);
        }

        if (mode is "immediate")
        {
            Immediate(monitors[0].WorkArea, n);
        }

        if (mode is "fresh" && OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            Freshness(monitors[0], n);
        }

        if (mode is "probe")
        {
            Probe(monitors, n);
        }

        if (mode is "coverprobe")
        {
            Console.WriteLine("Putting up one cover (ms):");
            Header();
            var area = monitors[0].WorkArea;
            CoverProbe.Run(area, n, (path, times) => Row($"{area.Width}x{area.Height}", path, times));
        }

        if (mode is "stack")
        {
            Console.WriteLine("Showing windows of other (busy) processes in their stacking order (ms):");
            Header();
            StackBench.Run(n, Row);
            Console.WriteLine();
        }

        if (mode is "taskbar-shared")
        {
            Console.WriteLine("An app with windows on both desktops, through Deskswap's ChangeApplier (design §9):");
            TaskbarBench.RunShared(n);
            Console.WriteLine();
        }

        if (mode is "undrawn")
        {
            Console.WriteLine("Whether the slide's check for undrawn windows takes drawn windows on screen for undrawn ones (read only):");
            UndrawnBench.Run(n);
            Console.WriteLine();
        }

        if (mode is "fingerprints")
        {
            Console.WriteLine("Reading the layout's window fingerprints through Deskswap's WindowFingerprints (read only; touches no window):");
            FingerprintBench.Run(n);
            Console.WriteLine();
        }

        if (mode is "taskbar-read")
        {
            Console.WriteLine("Reading the taskbars' buttons through Deskswap's TaskbarReader (read only; touches no window):");
            TaskbarReadBench.Run(n);
            Console.WriteLine();
        }

        if (mode is "taskbar")
        {
            Console.WriteLine("Taskbar button order when windows of other (busy) processes are hidden and shown again (ms):");
            Header();
            TaskbarBench.Run(n, Row);
            Console.WriteLine();
        }

        if (mode is "seams" && OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            Console.WriteLine("A slide's pictures moving: does a frame ever show them half moved?");
            SeamBench.Run(monitors[^1], n);
            Console.WriteLine();
        }

        if (mode is "coverup" && OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            Console.WriteLine("A switch under its cover: does the screen show the wallpaper before the cover is up?");
            string? coverMonitor = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_MONITOR");
            CoverUpBench.Run(coverMonitor is null ? monitors[^1] : monitors[int.Parse(coverMonitor, CultureInfo.InvariantCulture)], n);
            Console.WriteLine();
        }

        if (mode is "pace" && OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            Console.WriteLine("An animation WPF draws from CompositionTarget.Rendering, as the overview's: how evenly each monitor shows it:");
            PaceBench.Run(monitors, n);
            Console.WriteLine();
        }

        if (mode is "overview")
        {
            Console.WriteLine("The overview's cross-slide, driven as a shortcut drives it, with test windows of its own (frame times from the overview's own log lines):");
            OverviewBench.Run(MonitorLayout.Capture(), n);
            Console.WriteLine();
        }

        if (mode is "unhide")
        {
            Console.WriteLine("A Chromium window hidden for a while, shown again: what its first frames show (ms after the show):");
            UnhideBench.Run(n, Environment.GetEnvironmentVariable("DESKSWAP_BENCH_DIR") ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Deskswap.CaptureBench"));
            Console.WriteLine();
        }

        if (mode is "journal" or "journal-load")
        {
            Console.WriteLine(mode is "journal" ? "Writing the hidden-window journal (ms):" : "Writing the hidden-window journal while a big file is written through the file cache (ms):");
            Header();
            JournalBench.Run(n, Row, load: mode is "journal-load");
            Console.WriteLine();
        }

        if (mode is "dxgi" or "all" && OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            Duplications(monitors, n);
        }

        if (mode is "slide" or "all")
        {
            Slides(monitors, n);
        }

        return 0;
    }

    private static void Captures(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        Console.WriteLine("Capturing one monitor's work area, full size (ms):");
        Header();
        foreach (var monitor in monitors)
        {
            var area = monitor.WorkArea;
            string size = $"{area.Width}x{area.Height}";
            Row(size, "product: ScreenImage.Capture + Dispose", Measure(n, () =>
            {
                using var image = ScreenImage.Capture(area);
            }));
            Row(size, "gdi: new DIB, SRCCOPY|CAPTUREBLT (old)", Measure(n, () => Gdi.CaptureNew(area, captureBlt: true)));
            Row(size, "gdi: new DIB, SRCCOPY", Measure(n, () => Gdi.CaptureNew(area, captureBlt: false)));
            using (var buffer = new Gdi.Buffer(area.Width, area.Height))
            {
                Row(size, "gdi: reused DIB, SRCCOPY|CAPTUREBLT", Measure(n, () => buffer.Capture(area, captureBlt: true)));
                Row(size, "gdi: reused DIB, SRCCOPY", Measure(n, () => buffer.Capture(area, captureBlt: false)));
            }
        }

        Console.WriteLine();
    }

    /// <summary>
    /// The picture taken before a switch without a slide, for the desktop cards: card-sized straight from the screen,
    /// or full size into a pooled buffer (cut down after the switch).
    /// </summary>
    private static void Cards(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        Console.WriteLine("The cards' picture of one monitor, before the switch (ms):");
        Header();
        foreach (var monitor in monitors)
        {
            var bounds = monitor.Bounds;
            string size = $"{bounds.Width}x{bounds.Height}";
            Row(size, "ScreenCapture.Capture, 640 wide (halftone)", Measure(n, () => ScreenCapture.Capture(bounds, 640)));
            Row(size, "ScreenImage.Capture, full size + Dispose", Measure(n, () =>
            {
                using var image = ScreenImage.Capture(bounds, out _);
            }));
        }

        Console.WriteLine();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows8.0")]
    private static unsafe void Duplications(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        Console.WriteLine("DXGI Desktop Duplication, read back to memory (ms):");
        Header();
        foreach (var monitor in monitors)
        {
            var area = monitor.WorkArea;
            string size = $"{area.Width}x{area.Height}";
            uint* pixels = (uint*)NativeMemory.Alloc((nuint)(area.Width * area.Height * 4));
            try
            {
                var device = new List<double>();
                var duplicate = new List<double>();
                var first = new List<double>();
                var cold = new List<double>();
                for (int i = 0; i < Math.Min(n, 15); i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    using var duplication = Duplication.Create(monitor.Bounds);
                    if (duplication is null)
                    {
                        Console.WriteLine($"  {size}: no duplication for this monitor");
                        break;
                    }

                    long made = Stopwatch.GetTimestamp();
                    bool ok = duplication.Capture(area, pixels, 200, out _);
                    device.Add(duplication.CreationMs.Device);
                    duplicate.Add(duplication.CreationMs.Duplicate);
                    first.Add(Stopwatch.GetElapsedTime(made).TotalMilliseconds);
                    cold.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    if (!ok)
                    {
                        Console.WriteLine("  (no first frame)");
                    }
                }

                if (cold.Count == 0)
                {
                    continue;
                }

                Row(size, "cold: device", device);
                Row(size, "cold: DuplicateOutput", duplicate);
                Row(size, "cold: first frame, read back", first);
                Row(size, "cold: total", cold);

                long before = Environment.WorkingSet;
                using var process = Process.GetCurrentProcess();
                long privateBefore = process.PrivateMemorySize64;
                using var warm = Duplication.Create(monitor.Bounds)!;
                warm.Capture(area, pixels, 200, out _);
                process.Refresh();
                Console.WriteLine($"  device + duplication + textures: working set +{(Environment.WorkingSet - before) / 1048576.0:0.0} MB, private +{(process.PrivateMemorySize64 - privateBefore) / 1048576.0:0.0} MB");
                warm.Capture(area, pixels, 200, out _);
                int fresh = 0;
                Row(size, "warm: newest frame, read back", Measure(n, () =>
                {
                    warm.Capture(area, pixels, 0, out bool isNew);
                    fresh += isNew ? 1 : 0;
                }));
                Console.WriteLine($"  ({fresh} of {n + 3} warm captures had a new frame; last split: {warm.LastSplit})");

                // Same picture as GDI?
                _ = PInvoke.DwmFlush();
                warm.Capture(area, pixels, 0, out _);
                using var gdi = new Gdi.Buffer(area.Width, area.Height);
                gdi.Capture(area, captureBlt: false);
                int differ = 0;
                for (int y = 0; y < area.Height; y++)
                {
                    for (int x = 0; x < area.Width; x++)
                    {
                        if ((pixels[(y * area.Width) + x] & 0xFFFFFF) != gdi.Pixel(x, y))
                        {
                            differ++;
                        }
                    }
                }

                Console.WriteLine($"  {differ} of {area.Width * area.Height} pixels differ from a GDI capture taken right after");
                using var gdi2 = new Gdi.Buffer(area.Width, area.Height);
                gdi2.Capture(area, captureBlt: false);
                int gdiDiffer = 0;
                int maxDelta = 0;
                for (int y = 0; y < area.Height; y++)
                {
                    for (int x = 0; x < area.Width; x++)
                    {
                        uint a = gdi.Pixel(x, y);
                        uint b = gdi2.Pixel(x, y);
                        gdiDiffer += a != b ? 1 : 0;
                        uint d = pixels[(y * area.Width) + x] & 0xFFFFFF;
                        for (int c = 0; c < 24; c += 8)
                        {
                            maxDelta = Math.Max(maxDelta, Math.Abs((int)((d >> c) & 0xFF) - (int)((a >> c) & 0xFF)));
                        }
                    }
                }

                Console.WriteLine($"  two GDI captures in a row differ in {gdiDiffer} pixels; largest channel difference DXGI vs GDI {maxDelta}; samples DXGI/GDI: {string.Join(", ", Enumerable.Range(1, 4).Select(k => $"{pixels[(k * area.Height / 5 * area.Width) + (k * area.Width / 5)] & 0xFFFFFF:X6}/{gdi.Pixel(k * area.Width / 5, k * area.Height / 5):X6}"))}");
            }
            finally
            {
                NativeMemory.Free(pixels);
            }
        }

        Console.WriteLine();
    }

    private static unsafe void Probe(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        Console.WriteLine("Where GDI's time goes (ms):");
        Header();
        var area = monitors[0].WorkArea;
        var tiny = ScreenRect.FromSize(area.Left, area.Top, 16, 16);
        using (var small = new Gdi.Buffer(16, 16))
        {
            Row("16x16", "reused DIB, SRCCOPY", Measure(n, () => small.Capture(tiny, captureBlt: false)));
        }

        Row($"{area.Width}x{area.Height}", "new DIB, every page written (no capture)", Measure(n, () =>
        {
            using var fresh = new Gdi.Buffer(area.Width, area.Height);
            new Span<uint>(fresh.Bits, area.Width * area.Height).Fill(1);
        }));
        using (var kept = new Gdi.Buffer(area.Width, area.Height))
        {
            Row($"{area.Width}x{area.Height}", "reused DIB, every page written (no capture)", Measure(n, () => new Span<uint>(kept.Bits, area.Width * area.Height).Fill(1)));
        }

        using (var ddb = new Gdi.Compatible(area.Width, area.Height))
        {
            Row($"{area.Width}x{area.Height}", "reused compatible bitmap (DDB)", Measure(n, () => ddb.Capture(area)));
        }

        Row($"{area.Width}x{area.Height}", "new compatible bitmap (DDB)", Measure(n, () =>
        {
            using var ddb = new Gdi.Compatible(area.Width, area.Height);
            ddb.Capture(area);
        }));
        using var buffer = new Gdi.Buffer(area.Width, area.Height);
        Row($"{area.Width}x{area.Height}", "reused DIB, right after DwmFlush (flush untimed)", MeasureAfter(n, () => PInvoke.DwmFlush(), () => buffer.Capture(area, captureBlt: false)));
        Row($"{area.Width}x{area.Height}", "DwmFlush alone", Measure(n, () => PInvoke.DwmFlush()));
        Row($"{area.Width}x{area.Height}", "two back to back", Measure(n, () =>
        {
            buffer.Capture(area, captureBlt: false);
            buffer.Capture(area, captureBlt: false);
        }));
        var strips = Enumerable.Range(0, 4).Select(i => (Area: ScreenRect.FromSize(area.Left, area.Top + (i * area.Height / 4), area.Width, area.Height / 4), Buffer: new Gdi.Buffer(area.Width, area.Height / 4))).ToList();
        Row($"{area.Width}x{area.Height}", "4 strips on 4 threads", Measure(n, () => Parallel.ForEach(strips, s => s.Buffer.Capture(s.Area, captureBlt: false))));
        if (monitors.Count >= 2)
        {
            var other = monitors[1].WorkArea;
            using var second = new Gdi.Buffer(other.Width, other.Height);
            Row("both monitors", "one after the other", Measure(n, () =>
            {
                buffer.Capture(area, captureBlt: false);
                second.Capture(other, captureBlt: false);
            }));
            var union = new ScreenRect(Math.Min(area.Left, other.Left), Math.Min(area.Top, other.Top), Math.Max(area.Right, other.Right), Math.Max(area.Bottom, other.Bottom));
            using (var both = new Gdi.Buffer(union.Width, union.Height))
            {
                Row("both monitors", $"one capture of {union.Width}x{union.Height}", Measure(n, () => both.Capture(union, captureBlt: false)));
            }

            Row("both monitors", "on two threads", Measure(n, () => Parallel.Invoke(
                () => buffer.Capture(area, captureBlt: false),
                () => second.Capture(other, captureBlt: false))));
        }

        foreach (var strip in strips)
        {
            strip.Buffer.Dispose();
        }

        Console.WriteLine();
    }

    /// <summary>
    /// Whether a duplication frame taken right after a change already shows it: a window changes color, or a window
    /// hidden from capture appears, and the newest frame is read at once, or after one DwmFlush.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows8.0")]
    private static unsafe void Freshness(DisplayMonitor monitor, int n)
    {
        var area = monitor.WorkArea;
        var bounds = ScreenRect.FromSize(area.Left + 40, area.Top + 40, 60, 60);
        var hiddenBounds = ScreenRect.FromSize(area.Left + 120, area.Top + 40, 60, 60);
        using var duplication = Duplication.Create(monitor.Bounds)!;
        uint* pixels = (uint*)NativeMemory.Alloc((nuint)(area.Width * area.Height * 4));
        using var window = new TestWindow(bounds, 0x101010, TestWindowKind.Plain, hiddenFromCapture: false);
        using var excluded = new TestWindow(hiddenBounds, 0xF0F000, TestWindowKind.LayeredAlpha, hiddenFromCapture: true);
        TestWindow.Pump();
        _ = PInvoke.DwmFlush();
        duplication.Capture(area, pixels, 200, out _);
        int staleNow = 0, staleFlush = 0, gdiStale = 0, excludedSeen = 0;
        using var gdi = new Gdi.Buffer(area.Width, area.Height);
        for (int i = 0; i < n; i++)
        {
            uint color = (uint)(0x200000 + (i * 0x020301)) & 0xFFFFFF;
            window.Recolor(color);
            excluded.SetVisible(i % 2 == 0);
            TestWindow.Pump();
            duplication.Capture(area, pixels, 0, out _);
            staleNow += (pixels[((bounds.Top + 30 - area.Top) * area.Width) + bounds.Left + 30 - area.Left] & 0xFFFFFF) != color ? 1 : 0;
            gdi.Capture(area, captureBlt: false);
            gdiStale += gdi.Pixel(bounds.Left + 30 - area.Left, bounds.Top + 30 - area.Top) != color ? 1 : 0;


            window.Recolor(color ^ 0x0F0F0F);
            TestWindow.Pump();
            _ = PInvoke.DwmFlush();
            duplication.Capture(area, pixels, 0, out _);
            staleFlush += (pixels[((bounds.Top + 30 - area.Top) * area.Width) + bounds.Left + 30 - area.Left] & 0xFFFFFF) != (color ^ 0x0F0F0F) ? 1 : 0;
            excludedSeen += (pixels[((hiddenBounds.Top + 30 - area.Top) * area.Width) + hiddenBounds.Left + 30 - area.Left] & 0xFFFFFF) == 0xF0F000 ? 1 : 0;
        }

        var lags = new List<double>();
        for (int i = 0; i < n; i++)
        {
            uint color = (uint)(0x400000 + (i * 0x010203)) & 0xFFFFFF;
            window.Recolor(color);
            long changed = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(changed).TotalMilliseconds < 100)
            {
                duplication.Capture(area, pixels, 2, out _);
                if ((pixels[((bounds.Top + 30 - area.Top) * area.Width) + bounds.Left + 30 - area.Left] & 0xFFFFFF) == color)
                {
                    break;
                }
            }

            lags.Add(Stopwatch.GetElapsedTime(changed).TotalMilliseconds);
            Thread.Sleep(30);
        }

        Row("60x60 window", "change seen by duplication after", lags);
        NativeMemory.Free(pixels);
        Console.WriteLine($"Freshness over {n} changes: duplication stale right away {staleNow}, after one DwmFlush {staleFlush}; GDI stale right away {gdiStale}; window hidden from capture seen {excludedSeen} times.");
    }

    /// <summary>
    /// Whether a GDI capture taken at once, with no wait for the compositor, already reflects what Deskswap just did
    /// to its own windows: one left out of captures, one destroyed, one hidden.
    /// </summary>
    private static void Immediate(ScreenRect area, int n)
    {
        var bounds = ScreenRect.FromSize(area.Left + 40, area.Top + 40, 60, 60);
        var probe = ScreenRect.FromSize(area.Left, area.Top, 200, 200);
        int excludedSeen = 0, destroyedSeen = 0, hiddenSeen = 0, shownMissed = 0;
        for (int i = 0; i < n; i++)
        {
            foreach (var kind in new[] { TestWindowKind.LayeredAlpha, TestWindowKind.LayeredPerPixel })
            {
                uint color = 0xC03070 + (uint)i;
                using (var window = new TestWindow(bounds, color, kind, hiddenFromCapture: false))
                {
                    TestWindow.Pump();
                    _ = PInvoke.DwmFlush();
                    _ = PInvoke.DwmFlush();
                    shownMissed += Gdi.PixelAt(probe, bounds.Left + 30, bounds.Top + 30, captureBlt: false) != color ? 1 : 0;
                    window.SetHiddenFromCapture(true);
                    excludedSeen += Gdi.PixelAt(probe, bounds.Left + 30, bounds.Top + 30, captureBlt: false) == color ? 1 : 0;
                    window.SetHiddenFromCapture(false);
                    _ = PInvoke.DwmFlush();
                    _ = PInvoke.DwmFlush();
                    window.SetVisible(false);
                    hiddenSeen += Gdi.PixelAt(probe, bounds.Left + 30, bounds.Top + 30, captureBlt: false) == color ? 1 : 0;
                    window.SetVisible(true);
                    TestWindow.Pump();
                    _ = PInvoke.DwmFlush();
                    _ = PInvoke.DwmFlush();
                }

                destroyedSeen += Gdi.PixelAt(probe, bounds.Left + 30, bounds.Top + 30, captureBlt: false) == color ? 1 : 0;
            }
        }

        Console.WriteLine($"GDI capture at once, over {2 * n} layered windows: shown but missed {shownMissed}; just left out of captures but seen {excludedSeen}; just hidden but seen {hiddenSeen}; just destroyed but seen {destroyedSeen}.");
    }

    private static List<double> MeasureAfter(int n, Action before, Action action)
    {
        var times = new List<double>(n);
        for (int i = 0; i < n; i++)
        {
            before();
            long start = Stopwatch.GetTimestamp();
            action();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        return times;
    }

    private static void Slides(IReadOnlyList<DisplayMonitor> monitors, int n)
    {
        Console.WriteLine("Before the switch, as Deskswap does it: covers prepared on the slide thread while the pictures are taken, then covered (ms):");
        Header();
        using var slides = new SlideAnimator(ui: null);
        foreach (bool keep in new[] { true, false })
        {
            string when = keep ? "in a burst" : "first after idle";
            foreach (var monitor in monitors)
            {
                var (pictures, covers, total) = MeasureSlide(slides, n, [monitor.WorkArea], swap: false, keep);
                string size = $"{monitor.WorkArea.Width}x{monitor.WorkArea.Height}";
                Row(size, $"one monitor, {when}: pictures", pictures);
                Row(size, $"one monitor, {when}: covers", covers);
                Row(size, $"one monitor, {when}: total", total);
            }

            if (monitors.Count >= 2)
            {
                var areas = monitors.Take(2).Select(m => m.WorkArea).ToList();
                var (pictures, covers, total) = MeasureSlide(slides, n, areas, swap: true, keep);
                string size = string.Join('+', areas.Select(a => $"{a.Width}x{a.Height}"));
                Row(size, $"swap, {when}: pictures", pictures);
                Row(size, $"swap, {when}: covers", covers);
                Row(size, $"swap, {when}: total", total);
            }
        }

        ScreenImage.ReleaseKeptMemory();
        Console.WriteLine();
    }

    /// <summary>
    /// Deskswap's path before a switch, n times: prepare the covers, take the pictures, cover. With
    /// <paramref name="keep"/> false, the memory kept from the last slide is freed first, as after 10 s idle.
    /// </summary>
    private static (List<double> Pictures, List<double> Covers, List<double> Total) MeasureSlide(
        SlideAnimator slides, int n, List<ScreenRect> areas, bool swap, bool keep)
    {
        var pictures = new List<double>();
        var covers = new List<double>();
        var total = new List<double>();
        for (int i = -3; i < n; i++) // A few runs to warm up first.
        {
            if (!keep)
            {
                ScreenImage.ReleaseKeptMemory();
            }

            _ = PInvoke.DwmFlush();
            _ = PInvoke.DwmFlush();
            long start = Stopwatch.GetTimestamp();
            slides.Prepare([.. areas.Select(a => new CoverPlan(a, swap))]);
            var images = ScreenImage.CaptureAll(areas, out _);
            long captured = Stopwatch.GetTimestamp();
            var requests = images.Select((image, index) => new SlideCover(
                image!,
                SlideDirection.Left,
                swap ? areas[(index + 1) % areas.Count] : null)).ToList();
            int shown = slides.Cover(requests);
            long covered = Stopwatch.GetTimestamp();
            foreach (var image in images)
            {
                image?.Dispose();
            }

            slides.FinishAll();
            if (shown != areas.Count || slides.LastCoverCost.Prepared != areas.Count)
            {
                Console.WriteLine($"  (run {i}: {shown} of {areas.Count} covers shown, {slides.LastCoverCost.Prepared} prepared)");
            }

            if (i >= 0)
            {
                pictures.Add(Stopwatch.GetElapsedTime(start, captured).TotalMilliseconds);
                covers.Add(Stopwatch.GetElapsedTime(captured, covered).TotalMilliseconds);
                total.Add(Stopwatch.GetElapsedTime(start, covered).TotalMilliseconds);
            }
        }

        return (pictures, covers, total);
    }

    /// <summary>Puts a few small windows on screen for a moment and reads them back with each capture path.</summary>
    private static void Check(ScreenRect area)
    {
        Console.WriteLine("What a capture sees (a few small colored squares appear at the top left for a moment):");
        const int Size = 60;
        var cases = new (string Name, uint Rgb, TestWindowKind Kind, bool Hidden)[]
        {
            ("plain window", 0x2060E0, TestWindowKind.Plain, false),
            ("layered window, one alpha (like a slide cover)", 0xE020A0, TestWindowKind.LayeredAlpha, false),
            ("per-pixel layered window (like WPF with transparency)", 0x20C040, TestWindowKind.LayeredPerPixel, false),
            ("per-pixel layered window hidden from capture (like an indicator)", 0xE0A020, TestWindowKind.LayeredPerPixel, true),
            ("layered window hidden from capture (like a slide cover)", 0x20E0E0, TestWindowKind.LayeredAlpha, true),
            ("layered window at alpha 0, not hidden (like a cover prepared ahead)", 0xF0F0F0, TestWindowKind.LayeredInvisible, false),
        };
        var windows = new List<TestWindow>();
        try
        {
            for (int i = 0; i < cases.Length; i++)
            {
                var bounds = ScreenRect.FromSize(area.Left + 40 + (i * (Size + 20)), area.Top + 40, Size, Size);
                windows.Add(new TestWindow(bounds, cases[i].Rgb, cases[i].Kind, cases[i].Hidden));
            }

            for (int frame = 0; frame < 6; frame++)
            {
                TestWindow.Pump();
                _ = PInvoke.DwmFlush();
            }

            var captureArea = ScreenRect.FromSize(area.Left, area.Top, 40 + (cases.Length * (Size + 20)), 40 + Size + 20);
            for (int i = 0; i < cases.Length; i++)
            {
                int x = area.Left + 40 + (i * (Size + 20)) + (Size / 2);
                int y = area.Top + 40 + (Size / 2);
                uint with = Gdi.PixelAt(captureArea, x, y, captureBlt: true);
                uint without = Gdi.PixelAt(captureArea, x, y, captureBlt: false);
                string expected = cases[i].Hidden || cases[i].Kind == TestWindowKind.LayeredInvisible ? "left out" : "seen";
                Console.WriteLine(
                    $"  {cases[i].Name}: expected {expected}; CAPTUREBLT {Seen(with, cases[i].Rgb)}, plain SRCCOPY {Seen(without, cases[i].Rgb)}");
            }
        }
        finally
        {
            foreach (var window in windows)
            {
                window.Dispose();
            }
        }

        Console.WriteLine();

        static string Seen(uint pixel, uint rgb) => pixel == rgb ? "seen" : string.Create(CultureInfo.InvariantCulture, $"left out (#{pixel:X6})");
    }

    private static List<double> Measure(int n, Action action)
    {
        for (int i = 0; i < 3; i++)
        {
            action();
        }

        var times = new List<double>(n);
        for (int i = 0; i < n; i++)
        {
            long start = Stopwatch.GetTimestamp();
            action();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        return times;
    }

    private static void Header() =>
        Console.WriteLine($"  {"area",-22} {"path",-44} {"min",6} {"median",7} {"p90",6} {"max",6}");

    private static void Row(string size, string path, List<double> times)
    {
        var sorted = times.Order().ToList();
        double Percentile(double p) => sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(p * sorted.Count) - 1)];
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {size,-22} {path,-44} {sorted[0],6:0.0} {Percentile(0.5),7:0.0} {Percentile(0.9),6:0.0} {sorted[^1],6:0.0}"));
    }
}

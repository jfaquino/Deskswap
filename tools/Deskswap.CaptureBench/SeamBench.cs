using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Deskswap.Core;
using Deskswap.Platform;
using Windows.Win32;

namespace Deskswap.CaptureBench;

/// <summary>
/// Whether the screen ever shows a slide half moved (design §6.2): each frame the slide moves each picture of its row
/// with a call of its own, so a frame the compositor draws between two of them shows the pictures half moved. Two solid
/// pictures (red, then green) slide left over a blue window, as a slide moves them; Desktop Duplication films every
/// frame, and blue inside the area is the desktop showing through. A magenta window around the area stands for a
/// neighbouring monitor: red or green on it is a picture spilling over. Also checks that a cover goes up whole.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows8.0")]
internal static unsafe class SeamBench
{
    private const uint Red = 0xC00000;
    private const uint Green = 0x00A000;
    private const uint Blue = 0x0000FF;
    private const uint Magenta = 0xFF00FF;
    private const int Margin = 100;

    /// <summary>A thread held up this long between two moves stands for one preempted or kept waiting by Windows.</summary>
    private const double StallMs = 4;

    public static void Run(DisplayMonitor monitor, int n)
    {
        var work = monitor.WorkArea;
        var area = new ScreenRect(work.Left + 160, work.Top + 300, work.Right - 160, work.Top + 420);
        var around = new ScreenRect(area.Left - Margin, area.Top - 20, area.Right + Margin, area.Bottom + 20);
        using var duplication = Duplication.Create(monitor.Bounds);
        if (duplication is null)
        {
            Console.WriteLine("  No Desktop Duplication; skipped.");
            return;
        }

        using var neighbour = new TestWindow(around, Magenta, TestWindowKind.Plain, hiddenFromCapture: false);
        using var desktop = new TestWindow(area, Red, TestWindowKind.Plain, hiddenFromCapture: false);
        TestWindow.Pump();
        _ = PInvoke.DwmFlush();
        _ = PInvoke.DwmFlush();
        using var red = ScreenImage.Capture(area)!;
        desktop.Recolor(Green);
        _ = PInvoke.DwmFlush();
        using var green = ScreenImage.Capture(area)!;
        desktop.Recolor(Blue);
        TestWindow.Pump();
        _ = PInvoke.DwmFlush();

        Console.WriteLine($"  Area {area.Width}x{area.Height}, {n} slides each. Frames filmed; frames showing the desktop through between the pictures (seam) or at an edge; frames with a picture spilling over; slides with any of these.");
        foreach (var (name, stall, lastFirst) in new[]
        {
            ("before: first picture first", 0.0, false),
            ($"before, held up {StallMs} ms between pictures", StallMs, false),
            ("now: last picture first", 0.0, true),
            ($"now, held up {StallMs} ms between pictures", StallMs, true),
        })
        {
            var total = new Counts();
            for (int i = 0; i < n; i++)
            {
                total += Slide(duplication, area, around, red, green, stall, lastFirst);
            }

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {name,-40} filmed {total.Frames,5}  seam {total.Seam,3}  edge {total.Edge,3}  spill {total.Spill,3}  slides {total.Slides,3} of {n}; cover drawn in part going up: {total.Partial} frames"));
        }
    }

    private static Counts Slide(Duplication duplication, ScreenRect area, ScreenRect around, ScreenImage red, ScreenImage green, double stallMs, bool lastFirst)
    {
        int width = area.Width;

        // As a slide does: the cover is made ahead, transparent, while the picture is taken, then shown.
        var outgoing = ScreenCover.Prepare(area)!;
        for (int i = 0; i < 20; i++)
        {
            ScreenCover.PumpMessages();
            Thread.Sleep(1);
        }

        var counts = new Counts();
        using var stop = new ManualResetEventSlim();
        var film = new Thread(() => counts = Film(duplication, area, around, stop)) { IsBackground = true };
        film.Start();
        Thread.Sleep(50);
        outgoing.Show(red);
        var incoming = ScreenCover.Show(green, width, below: outgoing)!;
        Thread.Sleep(100);

        long start = 0;
        while (true)
        {
            ScreenCover.PumpMessages();
            _ = PInvoke.DwmFlush();
            long now = Stopwatch.GetTimestamp();
            start = start == 0 ? now : start;
            double elapsed = Stopwatch.GetElapsedTime(start, now).TotalMilliseconds;
            double position = DesktopSlides.Progress(elapsed, DesktopSlides.DurationMs) * width;
            var (first, second) = lastFirst ? (incoming, outgoing) : (outgoing, incoming);
            first.Slide((int)Math.Round(lastFirst ? width - position : -position));
            Stall(stallMs);
            second.Slide((int)Math.Round(lastFirst ? -position : width - position));
            if (elapsed >= DesktopSlides.DurationMs)
            {
                break;
            }
        }

        Thread.Sleep(80); // Duplication lags the screen.
        stop.Set();
        film.Join();
        outgoing.Dispose();
        incoming.Dispose();
        ScreenCover.PumpMessages();
        _ = PInvoke.DwmFlush();
        return counts with { Slides = counts.Seam + counts.Edge + counts.Spill > 0 ? 1 : 0 };
    }

    private static void Stall(double ms)
    {
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < ms)
        {
            Thread.SpinWait(100);
        }
    }

    /// <summary>Films one row of the screen until told to stop, sorting each new frame.</summary>
    private static Counts Film(Duplication duplication, ScreenRect area, ScreenRect around, ManualResetEventSlim stop)
    {
        var row = new ScreenRect(around.Left, area.Top + (area.Height / 2), around.Right, area.Top + (area.Height / 2) + 1);
        uint* pixels = (uint*)NativeMemory.Alloc((nuint)(row.Width * 4));
        var counts = new Counts();
        bool covered = false;
        try
        {
            while (!stop.IsSet)
            {
                if (!duplication.Capture(row, pixels, 20, out bool fresh) || !fresh)
                {
                    continue;
                }

                bool through = false, atEdge = false, spill = false, red = false, green = false;
                for (int x = 0; x < row.Width; x++)
                {
                    uint color = pixels[x] & 0xFFFFFF;
                    bool inside = x >= Margin && x < Margin + area.Width;
                    if (inside && Near(color, Blue))
                    {
                        through = true;
                        atEdge |= x < Margin + 8 || x >= Margin + area.Width - 8;
                    }
                    else if (!inside && (Near(color, Red) || Near(color, Green)))
                    {
                        spill = true;
                    }

                    red |= inside && Near(color, Red);
                    green |= inside && Near(color, Green);
                }

                if (!covered)
                {
                    // Until the cover is first seen whole (duplication lags the screen): is it ever drawn in part?
                    covered = red && !through && !green;
                    counts = counts with { Partial = counts.Partial + (red && !covered ? 1 : 0) };
                    continue;
                }

                counts = counts with
                {
                    Frames = counts.Frames + 1,
                    Seam = counts.Seam + (through && !atEdge ? 1 : 0),
                    Edge = counts.Edge + (through && atEdge ? 1 : 0),
                    Spill = counts.Spill + (spill ? 1 : 0),
                };
            }
        }
        finally
        {
            NativeMemory.Free(pixels);
        }

        return counts;
    }

    private static bool Near(uint color, uint target) =>
        Math.Abs((int)(color >> 16) - (int)(target >> 16)) < 40
        && Math.Abs((int)((color >> 8) & 0xFF) - (int)((target >> 8) & 0xFF)) < 40
        && Math.Abs((int)(color & 0xFF) - (int)(target & 0xFF)) < 40;

    private readonly record struct Counts(int Frames, int Seam, int Edge, int Spill, int Slides, int Partial)
    {
        public static Counts operator +(Counts a, Counts b) =>
            new(a.Frames + b.Frames, a.Seam + b.Seam, a.Edge + b.Edge, a.Spill + b.Spill, a.Slides + b.Slides, a.Partial + b.Partial);
    }
}

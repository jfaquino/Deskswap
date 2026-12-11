using System.Text;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.CaptureBench;

/// <summary>
/// Whether the slide's check for undrawn windows (design §6.2, <see cref="WindowDetail"/>) takes windows that have drawn
/// for undrawn ones. For every window on screen it makes, from the same moment, the two pictures the slide compares: the
/// window's card picture as Deskswap keeps it (the work area at 640 pixels wide, the window cut out and scaled to 360)
/// and the new desktop's picture the slide takes (the work area at full size). Both show the window drawn, so any
/// window found undrawn is a false positive. Read only: it moves, hides and saves nothing (pictures stay in memory).
/// </summary>
internal static class UndrawnBench
{
    /// <summary>As Deskswap's overview snapshots (DeskswapController.SnapshotWidth).</summary>
    private const int SnapshotWidth = 640;

    /// <summary>As Deskswap's window pictures (DeskswapController.WindowImageWidth).</summary>
    private const int WindowImageWidth = 360;

    public static void Run(int n)
    {
        var flagged = new Dictionary<string, int>();
        var flaggedScaled = new Dictionary<string, int>();
        var checkedCount = new Dictionary<string, int>();
        var shown = new HashSet<string>();
        for (int round = 0; round < n; round++)
        {
            var layout = MonitorLayout.Capture();
            var windows = new WindowInspector().Observe(layout, []).Where(w => w.IsVisible).ToList();
            foreach (var monitor in layout.Monitors)
            {
                using var image = ScreenImage.Capture(monitor.WorkArea);
                if (image is null || image.Downscale(SnapshotWidth) is not { } snapshot)
                {
                    continue;
                }

                double scale = snapshot.Width / (double)Math.Max(1, image.Source.Width);
                foreach (var window in windows.Where(w => w.Monitor == monitor.Id))
                {
                    nint handle = (nint)window.Id.Handle;
                    if (WindowInspector.IsMinimized(handle) || !WindowInspector.TryGetFrame(handle, out var frame, out _))
                    {
                        continue;
                    }

                    var relative = frame.Offset(-image.Source.Left, -image.Source.Top);
                    var area = new ScreenRect(
                        (int)(relative.Left * scale),
                        (int)(relative.Top * scale),
                        (int)Math.Ceiling(relative.Right * scale),
                        (int)Math.Ceiling(relative.Bottom * scale));
                    if (snapshot.Crop(area)?.Downscale(WindowImageWidth) is not { } card || image.DetailOf(frame) is not { } now)
                    {
                        continue;
                    }

                    var before = card.Detail();
                    string name = Name(window.Id, handle);
                    checkedCount[name] = checkedCount.GetValueOrDefault(name) + 1;

                    // As the slide measures it since #36: at the card picture's size.
                    if (image.DetailOf(frame, before.Width, before.Height) is { } scaled && WindowDetail.LooksUndrawn(before, scaled))
                    {
                        flaggedScaled[name] = flaggedScaled.GetValueOrDefault(name) + 1;
                        Console.WriteLine($"  {name}: undrawn at the card's size too (card {before.Count} cells, scaled {scaled.Count}).");
                        Console.WriteLine(Grids(before, scaled));
                    }

                    // As the slide measured it before: at full size.
                    if (!WindowDetail.LooksUndrawn(before, now))
                    {
                        continue;
                    }

                    flagged[name] = flagged.GetValueOrDefault(name) + 1;
                    if (shown.Add(name))
                    {
                        Console.WriteLine($"  {name} ({frame.Width}x{frame.Height}) looks undrawn though it is drawn: card picture {before.Count} cells with detail, full size {now.Count}.");
                        Console.WriteLine(Grids(before, now));
                    }
                }
            }

            Thread.Sleep(1000);
        }

        Console.WriteLine($"  Over {n} rounds, windows found undrawn while drawn (measured at full size / at the card's size):");
        foreach (var (name, count) in checkedCount.OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"    {name}: {flagged.GetValueOrDefault(name)} / {flaggedScaled.GetValueOrDefault(name)} of {count}");
        }
    }

    private static string Name(WindowId window, nint handle) =>
        (WindowInspector.GetAppPath(window) is { } path ? System.IO.Path.GetFileNameWithoutExtension(path) : "?") + " / " + WindowInspector.GetClassName(handle);

    /// <summary>The two 8 by 8 grids side by side: # where a cell holds detail.</summary>
    private static string Grids(WindowDetail before, WindowDetail now)
    {
        var text = new StringBuilder("      card     full size\n");
        for (int row = 0; row < WindowDetail.Side; row++)
        {
            text.Append("      ");
            Row(text, before, row);
            text.Append(' ');
            Row(text, now, row);
            text.Append('\n');
        }

        return text.ToString().TrimEnd('\n');

        static void Row(StringBuilder text, WindowDetail detail, int row)
        {
            for (int column = 0; column < WindowDetail.Side; column++)
            {
                text.Append((detail.Cells & (1UL << ((row * WindowDetail.Side) + column))) != 0 ? '#' : '.');
            }
        }
    }
}

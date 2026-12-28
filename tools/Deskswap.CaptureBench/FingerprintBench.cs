using System.Diagnostics;
using System.Globalization;
using System.IO;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.CaptureBench;

/// <summary>
/// What reading the layout's window fingerprints costs (design §5.3, m4-plan §2.7), on the real windows on screen, and
/// what they hold. Read only: it never touches a window, so it is safe with Deskswap running.
/// </summary>
internal static class FingerprintBench
{
    public static void Run(int n)
    {
        var layout = MonitorLayout.Capture();
        var windows = new WindowInspector().Observe(layout, []).Where(w => w.IsVisible).Select(w => w.Id).ToList();
        Console.WriteLine($"{windows.Count} windows Deskswap would manage.");
        if (windows.Count == 0)
        {
            return;
        }

        var cold = new List<double>();
        var warmAppIds = new List<double>();
        var renamed = new List<double>();
        var unchanged = new List<double>();
        var shared = new AppIds();
        for (int i = 0; i < n; i++)
        {
            // Every window new to the pool, and its app id not read before either (Deskswap's first save after it starts).
            var fingerprints = new WindowFingerprints(new AppIds());
            cold.Add(Time(() => fingerprints.Refresh(windows)));

            // Every window new to the pool, its app id already read for the taskbar (a window that just opened).
            var joined = new WindowFingerprints(shared);
            warmAppIds.Add(Time(() => joined.Refresh(windows)));

            // Every title changed (the most a 2 s save ever reads again), then nothing changed (the usual save).
            foreach (var window in windows)
            {
                joined.NoteRenamed((nint)window.Handle);
            }

            renamed.Add(Time(() => joined.Refresh(windows)));
            unchanged.Add(Time(() => joined.Refresh(windows)));
        }

        Console.WriteLine("Refresh, all windows at once (ms): median, p90, max; per window at the median");
        Report("new, app ids not read", cold, windows.Count);
        Report("new, app ids read", warmAppIds, windows.Count);
        Report("every title changed", renamed, windows.Count);
        Report("nothing changed", unchanged, windows.Count);

        var snapshotTimes = new List<double>();
        var stamped = new WindowFingerprints(shared);
        stamped.Refresh(windows);
        var session = WindowFingerprints.ReadSession();
        var snapshot = new PoolSnapshot([], [], [.. windows.Select(w => new WindowAssignment(w, default))], []);
        for (int i = 0; i < n; i++)
        {
            snapshotTimes.Add(Time(() => LayoutSaveCadence.Compare(snapshot, snapshot.WithIdentity(stamped.Get, session))));
        }

        Report("stamp and compare", snapshotTimes, windows.Count);
        Console.WriteLine();
        Console.WriteLine($"Session: booted {session.BootTime:u}, signed in {session.SignInTime:u}.");
        Console.WriteLine("What layout.json would hold for each window (app id | exe | class | title | monitor | placement):");
        foreach (var window in windows)
        {
            var fingerprint = stamped.Get(window)!;
            var monitor = layout.MonitorOf((nint)window.Handle)?.DeviceName;
            var placement = WindowOperations.ReadPlacement((nint)window.Handle, layout.Primary);
            Console.WriteLine($"  {fingerprint.AppId} | {Path.GetFileName(fingerprint.ExePath)} | {fingerprint.WindowClass} | {Short(fingerprint.Title)} | {monitor} | {placement?.State} {placement?.Bounds}{(shared.IsSettled(window) ? string.Empty : " | app not settled")}");
        }
    }

    private static double Time(Action action)
    {
        long started = Stopwatch.GetTimestamp();
        action();
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private static void Report(string what, List<double> times, int windows)
    {
        var sorted = times.Order().ToList();
        double median = sorted[sorted.Count / 2];
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {what,-24} {median,7:0.000} {sorted[(int)(sorted.Count * 0.9)],7:0.000} {sorted[^1],7:0.000}   {median * 1000 / windows,6:0} µs"));
    }

    private static string Short(string? title) => title is null ? "(none)" : title.Length <= 40 ? title : title[..37] + "...";
}

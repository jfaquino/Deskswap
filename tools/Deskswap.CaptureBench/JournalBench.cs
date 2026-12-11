using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Deskswap.Platform;
using Windows.Win32;
using Windows.Win32.System.ProcessStatus;

namespace Deskswap.CaptureBench;

/// <summary>
/// What writing the hidden-window journal (design §8.1) costs on a switch: Deskswap's own
/// <see cref="HiddenWindowJournal"/> (a switch records the windows it hides, then forgets the ones it shows), and the
/// same content written through file calls in other ways, as the journal was written before (a temp file replacing a
/// JSON file). Uses a file in the temp folder (normally the same drive as the real journal) with made-up entries; it
/// never touches the real journal or any window.
/// </summary>
/// <remarks>
/// Under load (<c>journal-load</c>), a thread of the bench writes a file through Windows' file cache as fast as it can
/// meanwhile, as a big download, a build or a backup does, alternating between two files of 2 GB in the same folder
/// (or in <c>DESKSWAP_BENCH_LOAD_DIR</c>). That fills the cache with pages waiting to be written, which is what
/// made the journal's file calls stall for tens to hundreds of ms on 11 December 2026 (smoke-test P9).
/// </remarks>
internal static class JournalBench
{
    /// <summary>A write slower than this counts as a stall.</summary>
    private const double StallMs = 20;

    private const long LoadFileBytes = 2L << 30;

    /// <summary>Runs the measurements.</summary>
    /// <param name="n">Runs per measurement.</param>
    /// <param name="row">Writes one result row.</param>
    /// <param name="load">Whether to write a big file meanwhile.</param>
    public static void Run(int n, Action<string, string, List<double>> row, bool load)
    {
        string folder = Path.Combine(Path.GetTempPath(), "Deskswap.JournalBench." + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        using var writer = load ? new LoadWriter(Environment.GetEnvironmentVariable("DESKSWAP_BENCH_LOAD_DIR") ?? folder) : null;
        try
        {
            if (writer is not null)
            {
                Thread.Sleep(5000); // Lets pages waiting to be written pile up first.
            }

            var stalls = new List<string>();
            foreach (int windows in new[] { 10, 30 })
            {
                var hide = Entries(windows, offset: 0);
                var show = Entries(windows, offset: 1000);
                string size = $"{windows} windows" + (load ? ", loaded" : string.Empty);

                // The product path, as a switch does it: record the hidden, then forget the shown (the journal holds
                // the other desktops' windows too, so it is never empty).
                string path = Path.Combine(folder, "journal.dat");
                using (var journal = new HiddenWindowJournal(path))
                {
                    journal.Record(show);
                    long faults = PageFaults();
                    var times = Measure(n, () =>
                    {
                        journal.Record(hide);
                        journal.Forget(hide.Select(e => e.Window));
                    });
                    faults = PageFaults() - faults;

                    // Control: as much allocated as the two writes' JSON, without the journal, to tell the garbage
                    // collector's fresh pages from faults on the journal's own view.
                    long control = PageFaults();
                    Measure(n, () =>
                    {
                        _ = Encoding.UTF8.GetBytes(Json(hide.Concat(show)));
                        _ = Encoding.UTF8.GetBytes(Json(show));
                    });
                    control = PageFaults() - control;
                    row(size, "HiddenWindowJournal Record + Forget (2 writes)", times);
                    stalls.Add(Stalls(size, "HiddenWindowJournal", times) + string.Create(
                        CultureInfo.InvariantCulture,
                        $"; {(double)faults / (n + 3):0.0} page faults a run in the process ({(double)control / (n + 3):0.0} allocating as much without it); pages locked: {journal.PagesLocked}"));
                    journal.Clear();
                }

                byte[] content = Encoding.UTF8.GetBytes(Json(hide.Concat(show)));
                string target = Path.Combine(folder, "plain.json");
                var steps = new double[4];
                var stalledSteps = new double[4];
                var replace = Measure(n, () =>
                {
                    Array.Clear(steps);
                    Replace(target, content, FileOptions.None, flush: false, steps);
                    if (steps.Sum() > StallMs)
                    {
                        for (int i = 0; i < steps.Length; i++)
                        {
                            stalledSteps[i] += steps[i];
                        }
                    }
                });
                row(size, "temp + replace, no flush (journal before)", replace);
                stalls.Add(Stalls(size, "temp + replace", replace) + string.Create(
                    CultureInfo.InvariantCulture, $"; in those: create {stalledSteps[0]:0} ms, write {stalledSteps[1]:0}, close {stalledSteps[2]:0}, rename {stalledSteps[3]:0}"));
                var flushed = Measure(n, () => Replace(target, content, FileOptions.WriteThrough, flush: true, steps));
                row(size, "temp + flush to disk + replace", flushed);
                stalls.Add(Stalls(size, "temp + flush + replace", flushed));
                var overwrite = Measure(n, () => File.WriteAllBytes(target, content));
                row(size, "overwrite in place (no flush)", overwrite);
                stalls.Add(Stalls(size, "overwrite in place", overwrite));
            }

            OtherFiles(n, row, stalls, folder, load);

            Console.WriteLine();
            foreach (string line in stalls)
            {
                Console.WriteLine("  " + line);
            }

            if (writer is not null)
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Meanwhile the load wrote {writer.Bytes / (double)(1 << 30):0.0} GB at {writer.Bytes / writer.Elapsed.TotalSeconds / (1 << 20):0} MB/s."));
            }
        }
        finally
        {
            writer?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Deskswap's other files written from the UI thread (smoke-test P10): a log line appended as <c>Log</c> did (a
    /// length check, then <c>File.AppendAllText</c>), and <c>layout.json</c> saved as <c>LayoutStore</c> did (about
    /// 4 KB through a temp file and a rename).
    /// </summary>
    private static void OtherFiles(int n, Action<string, string, List<double>> row, List<string> stalls, string folder, bool load)
    {
        string area = load ? "log, layout, loaded" : "log, layout";
        string line = $"2026-12-11 09:43:26.945 INFO Desktop slide: 54 frames in 458 ms, typical 8.4 ms, worst 14.5 ms, 3 late; {new string('x', 300)}{Environment.NewLine}";
        string log = Path.Combine(folder, "deskswap.log");
        var append = Measure(n, () =>
        {
            var file = new FileInfo(log);
            if (file.Exists && file.Length > 1024 * 1024)
            {
                File.Move(log, log + ".old", overwrite: true);
            }

            File.AppendAllText(log, line);
        });
        row(area, "log line appended (Log before)", append);
        stalls.Add(Stalls(area, "log line appended", append));

        byte[] layout = Encoding.UTF8.GetBytes(new string('l', 4186));
        string layoutPath = Path.Combine(folder, "layout.json");
        var steps = new double[4];
        var save = Measure(n, () => Replace(layoutPath, layout, FileOptions.None, flush: false, steps));
        row(area, "layout saved, temp + replace (before)", save);
        stalls.Add(Stalls(area, "layout saved", save));

        // Since P10: the caller only queues; the writer's thread does the same file calls.
        using var writer = new BackgroundFileWriter("Journal bench writer");
        string queuedLog = Path.Combine(folder, "queued.log");
        var queuedAppend = Measure(n, () => writer.Append(queuedLog, line, 1024 * 1024));
        row(area, "log line queued (BackgroundFileWriter)", queuedAppend);
        stalls.Add(Stalls(area, "log line queued", queuedAppend));
        string layoutText = Encoding.UTF8.GetString(layout);
        string queuedLayout = Path.Combine(folder, "queued-layout.json");
        var queuedSave = Measure(n, () => writer.Replace(queuedLayout, layoutText));
        row(area, "layout save queued (BackgroundFileWriter)", queuedSave);
        stalls.Add(Stalls(area, "layout save queued", queuedSave));
        long start = Stopwatch.GetTimestamp();
        bool flushed = writer.Flush(TimeSpan.FromSeconds(30));
        stalls.Add(string.Create(CultureInfo.InvariantCulture, $"{area}: the writer's thread caught up {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms after the last request{(flushed ? string.Empty : " (not within 30 s)")}"));
    }

    private static string Stalls(string size, string path, List<double> times) => string.Create(
        CultureInfo.InvariantCulture,
        $"{size}, {path}: {times.Count(t => t > StallMs)} of {times.Count} over {StallMs:0} ms, {times.Sum():0} ms in all");

    /// <summary>A temp file written and renamed over the target; the time of each step goes in <paramref name="steps"/>.</summary>
    private static void Replace(string path, byte[] content, FileOptions options, bool flush, double[] steps)
    {
        string temp = path + ".tmp";
        long mark = Stopwatch.GetTimestamp();
        var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, options);
        steps[0] += Lap(ref mark);
        try
        {
            stream.Write(content);
            stream.Flush(flushToDisk: flush);
            steps[1] += Lap(ref mark);
        }
        finally
        {
            stream.Dispose();
            steps[2] += Lap(ref mark);
        }

        File.Move(temp, path, overwrite: true);
        steps[3] += Lap(ref mark);
    }

    private static double Lap(ref long mark)
    {
        long now = Stopwatch.GetTimestamp();
        double ms = Stopwatch.GetElapsedTime(mark, now).TotalMilliseconds;
        mark = now;
        return ms;
    }

    private static unsafe long PageFaults()
    {
        PROCESS_MEMORY_COUNTERS counters = default;
        counters.cb = (uint)sizeof(PROCESS_MEMORY_COUNTERS);
        return PInvoke.GetProcessMemoryInfo(PInvoke.GetCurrentProcess(), &counters, counters.cb) ? counters.PageFaultCount : -1;
    }

    private static List<JournalEntry> Entries(int count, int offset) =>
        [.. Enumerable.Range(offset, count).Select(i => new JournalEntry(0x10000 + i, 4000 + i, 638_000_000_000_000_000 + i, $"Window number {i} - Some App"))];

    private static string Json(IEnumerable<JournalEntry> entries) =>
        "{\"schemaVersion\":1,\"windows\":[" + string.Join(',', entries.Select(e =>
            $"{{\"handle\":{e.Handle},\"processId\":{e.ProcessId},\"processStartTicks\":{e.ProcessStartTicks},\"title\":\"{e.Title}\"}}")) + "]}";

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

    /// <summary>Writes big files through the file cache on a thread of its own until disposed.</summary>
    private sealed class LoadWriter : IDisposable
    {
        private readonly string _folder;
        private readonly Thread _thread;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private volatile bool _stop;
        private long _bytes;

        public LoadWriter(string folder)
        {
            _folder = folder;
            Directory.CreateDirectory(folder);
            _thread = new Thread(Write) { IsBackground = true, Name = "Journal bench load" };
            _thread.Start();
        }

        public long Bytes => Interlocked.Read(ref _bytes);

        public TimeSpan Elapsed => _clock.Elapsed;

        public void Dispose()
        {
            if (_stop)
            {
                return;
            }

            _stop = true;
            _thread.Join();
            for (int i = 0; i < 2; i++)
            {
                File.Delete(FilePath(i));
            }
        }

        private string FilePath(int i) => Path.Combine(_folder, $"Deskswap.JournalBench.load{i}.bin");

        private void Write()
        {
            byte[] buffer = new byte[4 << 20];
            Random.Shared.NextBytes(buffer);
            for (int i = 0; !_stop; i++)
            {
                using var stream = new FileStream(FilePath(i % 2), FileMode.Create, FileAccess.Write, FileShare.None, 0);
                for (long written = 0; written < LoadFileBytes && !_stop; written += buffer.Length)
                {
                    stream.Write(buffer);
                    Interlocked.Add(ref _bytes, buffer.Length);
                }
            }
        }
    }
}

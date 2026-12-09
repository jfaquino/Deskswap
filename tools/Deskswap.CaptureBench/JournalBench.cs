using System.Diagnostics;
using System.IO;
using System.Text;
using Deskswap.Platform;

namespace Deskswap.CaptureBench;

/// <summary>
/// What writing the hidden-window journal (design §8.1) costs on a switch: Deskswap's own
/// <see cref="HiddenWindowJournal"/> (a switch records the windows it hides, then forgets the ones it shows), and the
/// same file written in other ways, to see what forcing it to disk costs. Uses a file in the temp folder (normally the
/// same drive as the real journal) with made-up entries; it never touches the real journal or any window.
/// </summary>
internal static class JournalBench
{
    /// <summary>Runs the measurements.</summary>
    /// <param name="n">Runs per measurement.</param>
    /// <param name="row">Writes one result row.</param>
    public static void Run(int n, Action<string, string, List<double>> row)
    {
        string folder = Path.Combine(Path.GetTempPath(), "Deskswap.JournalBench." + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        try
        {
            foreach (int windows in new[] { 10, 30 })
            {
                var hide = Entries(windows, offset: 0);
                var show = Entries(windows, offset: 1000);
                string size = $"{windows} windows";

                // The product path, as a switch does it: record the hidden, then forget the shown (the journal holds
                // the other desktops' windows too, so it is never empty).
                string path = Path.Combine(folder, "journal.json");
                var journal = new HiddenWindowJournal(path);
                journal.Record(show);
                row(size, "HiddenWindowJournal Record + Forget (2 writes)", Measure(n, () =>
                {
                    journal.Record(hide);
                    journal.Forget(hide.Select(e => e.Window));
                }));
                journal.Clear();

                byte[] content = Encoding.UTF8.GetBytes(Json(hide.Concat(show)));
                string target = Path.Combine(folder, "plain.json");
                row(size, "temp + flush to disk + replace", Measure(n, () => Replace(target, content, FileOptions.WriteThrough, flush: true)));
                row(size, "temp + replace (no flush)", Measure(n, () => Replace(target, content, FileOptions.None, flush: false)));
                row(size, "overwrite in place (no flush)", Measure(n, () => File.WriteAllBytes(target, content)));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Replace(string path, byte[] content, FileOptions options, bool flush)
    {
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, options))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: flush);
        }

        File.Move(temp, path, overwrite: true);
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
}

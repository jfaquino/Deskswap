using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Writes the log, <c>layout.json</c> and <c>settings.json</c> off the UI thread (design §10, §12): a file call can
/// wait hundreds of ms while another app writes a lot, and on the UI thread that delays the next switch (smoke-test
/// P10). The hidden-window journal is not written here: it is written through its own mapped view, before the hides
/// (design §8.1).
/// </summary>
internal static class AppFiles
{
    /// <summary>How long exiting waits for queued writes.</summary>
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Gets the writer. It lives as long as the process; <see cref="Flush"/> before exiting.</summary>
    public static BackgroundFileWriter Writer { get; } = Create();

    /// <summary>Waits (up to 5 s) for everything queued to be written. Call before the process exits.</summary>
    public static void Flush() => Writer.Flush(FlushTimeout);

    private static BackgroundFileWriter Create()
    {
        var writer = new BackgroundFileWriter("Deskswap file writer");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => writer.Flush(FlushTimeout); // In case an exit path forgets.
        return writer;
    }
}

namespace Deskswap.Platform.Tests;

/// <summary>Smoke-test P10: the log and the layout are written off the caller's thread, in order, and never lost on a flush.</summary>
public sealed class BackgroundFileWriterTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "deskswap-tests", Guid.NewGuid().ToString("N"));

    private string LogPath => Path.Combine(_directory, "deskswap.log");

    [Fact]
    public void Appends_are_written_in_order()
    {
        using var writer = new BackgroundFileWriter("test");

        for (int i = 0; i < 100; i++)
        {
            Assert.True(writer.Append(LogPath, $"line {i}\n"));
        }

        Assert.True(writer.Flush(Timeout));
        Assert.Equal(Enumerable.Range(0, 100).Select(i => $"line {i}"), File.ReadAllLines(LogPath));
    }

    [Fact]
    public void Append_returns_without_waiting_for_the_disk()
    {
        using var writer = new BackgroundFileWriter("test");
        using var release = new ManualResetEventSlim();
        writer.Post(() => release.Wait(Timeout)); // A write held up, as by the file cache under load.

        var watch = System.Diagnostics.Stopwatch.StartNew();
        writer.Append(LogPath, "line\n");
        writer.Replace(Path.Combine(_directory, "layout.json"), "{}");
        watch.Stop();

        Assert.False(File.Exists(LogPath));
        Assert.True(watch.ElapsedMilliseconds < 1000);
        release.Set();
        Assert.True(writer.Flush(Timeout));
        Assert.Equal("line\n", File.ReadAllText(LogPath));
    }

    [Fact]
    public void Flush_times_out_while_a_write_is_held_up()
    {
        using var writer = new BackgroundFileWriter("test");
        using var release = new ManualResetEventSlim();
        writer.Post(() => release.Wait(Timeout));

        Assert.False(writer.Flush(TimeSpan.FromMilliseconds(50)));

        release.Set();
        Assert.True(writer.Flush(Timeout));
    }

    [Fact]
    public void A_waiting_replacement_writes_only_the_newest_content()
    {
        string path = Path.Combine(_directory, "layout.json");
        int writes = 0;
        using var writer = new BackgroundFileWriter("test");
        using var release = new ManualResetEventSlim();
        writer.Post(() => release.Wait(Timeout));

        writer.Replace(path, "first");
        writer.Replace(path, "second");
        writer.Replace(path, "third");
        writer.Post(() => writes = Directory.GetFiles(_directory).Length); // After the one replacement queued.
        release.Set();

        Assert.True(writer.Flush(Timeout));
        Assert.Equal("third", File.ReadAllText(path));
        Assert.Equal(1, writes);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_failed_replacement_is_reported()
    {
        string path = Path.Combine(_directory, "layout.json");
        Directory.CreateDirectory(path); // A folder where the file should go: the rename fails.
        Exception? failure = null;
        using var writer = new BackgroundFileWriter("test");

        writer.Replace(path, "{}", ex => failure = ex);

        Assert.True(writer.Flush(Timeout));
        Assert.NotNull(failure);
    }

    [Fact]
    public void A_long_file_starts_over_and_keeps_the_old_one()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(LogPath, new string('x', 2000));
        using var writer = new BackgroundFileWriter("test");

        writer.Append(LogPath, "new\n", rotateAtBytes: 1000);

        Assert.True(writer.Flush(Timeout));
        Assert.Equal("new\n", File.ReadAllText(LogPath));
        Assert.Equal(2000, new FileInfo(LogPath + ".old").Length);
    }

    [Fact]
    public void Appends_beyond_the_backlog_are_left_out_and_counted()
    {
        using var writer = new BackgroundFileWriter("test", maxPendingChars: 20);
        using var release = new ManualResetEventSlim();
        writer.Post(() => release.Wait(Timeout));

        Assert.True(writer.Append(LogPath, "0123456789\n")); // 11 characters.
        Assert.False(writer.Append(LogPath, "0123456789\n"));
        Assert.False(writer.Append(LogPath, "0123456789\n"));
        release.Set();
        Assert.True(writer.Flush(Timeout));
        Assert.True(writer.Append(LogPath, "after\n")); // Room again once written.

        Assert.True(writer.Flush(Timeout));
        string[] lines = File.ReadAllLines(LogPath);
        Assert.Equal("0123456789", lines[0]);
        Assert.Contains("2 more lines were left out", lines[1], StringComparison.Ordinal);
        Assert.Equal("after", lines[2]);
    }

    [Fact]
    public void Dispose_writes_what_is_queued()
    {
        var writer = new BackgroundFileWriter("test");
        for (int i = 0; i < 10; i++)
        {
            writer.Append(LogPath, $"{i}\n");
        }

        writer.Replace(Path.Combine(_directory, "layout.json"), "{}");

        writer.Dispose();

        Assert.Equal(10, File.ReadAllLines(LogPath).Length);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(_directory, "layout.json")));
        Assert.Throws<ObjectDisposedException>(() => writer.Append(LogPath, "late\n"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}

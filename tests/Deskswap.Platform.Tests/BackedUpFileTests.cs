namespace Deskswap.Platform.Tests;

/// <summary>Design §10, m4-plan §2.3: a settings file with a last good copy, and what happens when it is corrupt.</summary>
public sealed class BackedUpFileTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "deskswap-tests", Guid.NewGuid().ToString("N"));
    private readonly BackgroundFileWriter _writer = new("test");
    private readonly BackedUpFile _file;

    public BackedUpFileTests()
    {
        Directory.CreateDirectory(_directory);
        _file = new BackedUpFile(Path.Combine(_directory, "settings.json"), _writer);
    }

    [Fact]
    public void No_file_loads_nothing_and_quarantines_nothing()
    {
        var load = _file.Load(IsValid);

        Assert.Equal(BackedUpFileSource.Missing, load.Source);
        Assert.Null(load.Text);
        Assert.Empty(load.Quarantined);
    }

    [Fact]
    public void A_good_file_loads_and_becomes_the_backup()
    {
        File.WriteAllText(_file.Path, "{good}");

        var load = _file.Load(IsValid);
        Assert.True(_writer.Flush(Timeout));

        Assert.Equal(BackedUpFileSource.File, load.Source);
        Assert.Equal("{good}", load.Text);
        Assert.Equal("{good}", File.ReadAllText(_file.BackupPath));
    }

    [Fact]
    public void A_corrupt_file_is_quarantined_and_the_backup_used()
    {
        File.WriteAllText(_file.Path, "garbage");
        File.WriteAllText(_file.BackupPath, "{previous}");

        var load = _file.Load(IsValid);

        Assert.Equal(BackedUpFileSource.Backup, load.Source);
        Assert.Equal("{previous}", load.Text);
        string quarantined = Assert.Single(load.Quarantined);
        Assert.StartsWith(_file.Path + ".corrupt-", quarantined, StringComparison.Ordinal);
        Assert.Equal("garbage", File.ReadAllText(quarantined));
        Assert.False(File.Exists(_file.Path));
        Assert.Equal("{previous}", File.ReadAllText(_file.BackupPath));
    }

    [Fact]
    public void A_corrupt_file_without_a_backup_falls_back_to_the_defaults()
    {
        File.WriteAllText(_file.Path, "garbage");

        var load = _file.Load(IsValid);

        Assert.Equal(BackedUpFileSource.Defaults, load.Source);
        Assert.Null(load.Text);
        Assert.Equal("garbage", File.ReadAllText(Assert.Single(load.Quarantined)));
    }

    [Fact]
    public void A_corrupt_file_with_a_corrupt_backup_falls_back_to_the_defaults_and_keeps_both()
    {
        File.WriteAllText(_file.Path, "garbage");
        File.WriteAllText(_file.BackupPath, "more garbage");

        var load = _file.Load(IsValid);

        Assert.Equal(BackedUpFileSource.Defaults, load.Source);
        Assert.Equal(2, load.Quarantined.Count);
        Assert.Equal("garbage", File.ReadAllText(load.Quarantined[0]));
        Assert.Equal("more garbage", File.ReadAllText(load.Quarantined[1]));
        Assert.False(File.Exists(_file.BackupPath));
    }

    [Fact]
    public void A_locked_file_is_unreadable_and_not_quarantined()
    {
        File.WriteAllText(_file.Path, "{good}");
        using var locked = new FileStream(_file.Path, FileMode.Open, FileAccess.Read, FileShare.None);

        var load = _file.Load(IsValid);

        Assert.Equal(BackedUpFileSource.Unreadable, load.Source);
        Assert.NotNull(load.Error);
        Assert.Empty(load.Quarantined);
    }

    [Fact]
    public void The_first_save_creates_the_file()
    {
        _file.Save("{first}");
        Assert.True(_writer.Flush(Timeout));

        Assert.Equal("{first}", File.ReadAllText(_file.Path));
        Assert.False(File.Exists(_file.BackupPath));
    }

    [Fact]
    public void A_save_keeps_the_previous_copy_as_the_backup()
    {
        _file.Save("{first}");
        Assert.True(_writer.Flush(Timeout));
        _file.Save("{second}");
        Assert.True(_writer.Flush(Timeout));

        Assert.Equal("{second}", File.ReadAllText(_file.Path));
        Assert.Equal("{first}", File.ReadAllText(_file.BackupPath));
        Assert.False(File.Exists(_file.Path + ".tmp"));
    }

    [Fact]
    public void After_a_corruption_the_backup_brings_back_the_last_good_file()
    {
        File.WriteAllText(_file.Path, "{edited by hand}");
        _file.Load(IsValid); // Started once with it.
        Assert.True(_writer.Flush(Timeout));
        File.WriteAllText(_file.Path, "garbage");

        var load = _file.Load(IsValid);

        Assert.Equal(BackedUpFileSource.Backup, load.Source);
        Assert.Equal("{edited by hand}", load.Text);
    }

    public void Dispose()
    {
        _writer.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private static bool IsValid(string text) => text.StartsWith('{');
}

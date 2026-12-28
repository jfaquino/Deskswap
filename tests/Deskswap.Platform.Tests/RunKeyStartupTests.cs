using Deskswap.Core;
using Microsoft.Win32;

namespace Deskswap.Platform.Tests;

/// <summary>The Run value and Windows' switch for it, in keys of the test's own: never the real ones.</summary>
public sealed class RunKeyStartupTests : IDisposable
{
    private readonly string _key = $@"Software\Deskswap.Tests.{Guid.NewGuid():N}";
    private readonly string _folder = Directory.CreateTempSubdirectory("deskswap startup ").FullName;
    private readonly string _here;
    private readonly RunKeyStartup _startup;

    public RunKeyStartupTests()
    {
        _here = Path.Combine(_folder, "Deskswap.exe");
        _startup = new RunKeyStartup(_here, $@"{_key}\Run", $@"{_key}\Approved");
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void It_is_off_until_turned_on_and_turning_it_off_removes_the_value()
    {
        Assert.Equal(StartupStatus.Off, _startup.Read().Status);
        _startup.TurnOff(); // Nothing to remove.

        _startup.TurnOn();
        Assert.Equal($"\"{_here}\" --startup", Command);
        Assert.Equal(new StartupState(StartupStatus.On), _startup.Read());

        _startup.TurnOff();
        Assert.Null(Command);
        Assert.Equal(StartupStatus.Off, _startup.Read().Status);
    }

    [Fact]
    public void Other_apps_values_are_left_alone()
    {
        Set("Run", "Other", "other.exe");

        _startup.TurnOn();
        _startup.TurnOff();

        using var run = Registry.CurrentUser.OpenSubKey($@"{_key}\Run");
        Assert.Equal(["Other"], run!.GetValueNames());
    }

    [Fact]
    public void Turned_off_in_Windows_it_stays_off_when_turned_on_here()
    {
        byte[] off = [3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];
        Set("Approved", RunKeyStartup.ValueName, off);

        _startup.TurnOn();

        Assert.Equal(StartupStatus.OffInWindows, _startup.Read().Status);
        using var approved = Registry.CurrentUser.OpenSubKey($@"{_key}\Approved");
        Assert.Equal(off, approved!.GetValue(RunKeyStartup.ValueName));
    }

    [Fact]
    public void A_moved_copy_is_registered_where_it_is_now()
    {
        string old = StartWithWindows.Command(Path.Combine(_folder, "old", "Deskswap.exe"));
        Set("Run", RunKeyStartup.ValueName, old);

        Assert.Equal(old, _startup.FixStalePath());
        Assert.Equal(StartWithWindows.Command(_here), Command);
        Assert.Null(_startup.FixStalePath());
    }

    [Fact]
    public void Another_copy_that_exists_keeps_its_place()
    {
        string installed = Path.Combine(_folder, "installed.exe");
        File.WriteAllBytes(installed, []);
        Set("Run", RunKeyStartup.ValueName, StartWithWindows.Command(installed));

        Assert.Null(_startup.FixStalePath());
        Assert.Equal(new StartupState(StartupStatus.On, installed), _startup.Read());
    }

    [Fact]
    public void A_copy_on_a_drive_that_is_not_there_keeps_its_place()
    {
        char? unused = Enumerable.Range('D', 23).Select(c => (char)c).Where(c => !Directory.Exists($@"{c}:\")).Select(c => (char?)c).LastOrDefault();
        Assert.SkipWhen(unused is null, "Every drive letter is in use.");
        string command = StartWithWindows.Command($@"{unused}:\Deskswap\Deskswap.exe");
        Set("Run", RunKeyStartup.ValueName, command);

        Assert.Null(_startup.FixStalePath());
        Assert.Equal(command, Command);
    }

    [Fact]
    public void Nothing_registered_stays_so()
    {
        Assert.Null(_startup.FixStalePath());
        Assert.Null(Command);
    }

    private string? Command
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey($@"{_key}\Run");
            return run?.GetValue(RunKeyStartup.ValueName) as string;
        }
    }

    private void Set(string key, string name, object value)
    {
        using var opened = Registry.CurrentUser.CreateSubKey($@"{_key}\{key}");
        opened.SetValue(name, value);
    }
}

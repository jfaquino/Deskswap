using System.Xml.Linq;

namespace Deskswap.Core.Tests;

/// <summary>m4-plan §2.5: the scheduled task that starts Deskswap as administrator, and what a registered one does.</summary>
public class StartupTaskTests
{
    private const string Here = @"C:\Program Files\Ñandú & <co>\Deskswap.exe";
    private const string Elsewhere = @"D:\Portable apps\Deskswap.exe";
    private const string User = "S-1-5-21-1-2-3-1001";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [Fact]
    public void It_starts_when_this_user_signs_in_and_only_then()
    {
        var trigger = Assert.Single(Task().Element(Ns + "Triggers")!.Elements());

        Assert.Equal(Ns + "LogonTrigger", trigger.Name);
        Assert.Equal("true", trigger.Element(Ns + "Enabled")!.Value);
        Assert.Equal(User, trigger.Element(Ns + "UserId")!.Value);
    }

    [Fact]
    public void It_runs_as_this_user_on_their_screen_with_the_highest_rights()
    {
        var principal = Assert.Single(Task().Element(Ns + "Principals")!.Elements());

        Assert.Equal(User, principal.Element(Ns + "UserId")!.Value);
        Assert.Equal("InteractiveToken", principal.Element(Ns + "LogonType")!.Value);
        Assert.Equal("HighestAvailable", principal.Element(Ns + "RunLevel")!.Value);
        Assert.Equal(principal.Attribute("id")!.Value, Task().Element(Ns + "Actions")!.Attribute("Context")!.Value);
    }

    [Theory]
    [InlineData("Priority", "5")]
    [InlineData("ExecutionTimeLimit", "PT0S")]
    [InlineData("DisallowStartIfOnBatteries", "false")]
    [InlineData("StopIfGoingOnBatteries", "false")]
    [InlineData("MultipleInstancesPolicy", "IgnoreNew")]
    [InlineData("AllowHardTerminate", "false")]
    [InlineData("Enabled", "true")]
    public void Its_settings_suit_an_app_that_stays(string setting, string value)
    {
        Assert.Equal(value, Task().Element(Ns + "Settings")!.Element(Ns + setting)!.Value);
    }

    [Fact]
    public void It_starts_the_executable_like_the_Run_value_does()
    {
        string xml = StartupTask.Xml(Here, User);
        var exec = Assert.Single(Task().Element(Ns + "Actions")!.Elements());

        Assert.Equal(Here, exec.Element(Ns + "Command")!.Value);
        Assert.Equal("--startup", exec.Element(Ns + "Arguments")!.Value);
        Assert.Contains(@"C:\Program Files\Ñandú &amp; &lt;co&gt;\Deskswap.exe", xml, StringComparison.Ordinal);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_administrators_can_change_it_and_the_user_can_read_it()
    {
        Assert.Equal(
            $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FR;;;{User})",
            Task().Element(Ns + "RegistrationInfo")!.Element(Ns + "SecurityDescriptor")!.Value);
    }

    [Theory]
    [InlineData("Deskswap.exe")]
    [InlineData(@"C:\a""b\Deskswap.exe")]
    public void A_path_that_cannot_be_registered_is_refused(string path)
    {
        Assert.Throws<ArgumentException>(() => StartupTask.Xml(path, User));
    }

    [Fact]
    public void Each_user_has_a_task_of_their_own()
    {
        Assert.Equal("Deskswap startup " + User, StartupTask.NameFor(User));
    }

    [Theory]
    [InlineData(Here, false, StartupTaskStatus.On, null)]
    [InlineData(@"c:\program files\ÑANDÚ & <CO>\deskswap.exe", true, StartupTaskStatus.On, null)]
    [InlineData(Elsewhere, false, StartupTaskStatus.On, Elsewhere)]
    [InlineData(Elsewhere, true, StartupTaskStatus.CopyGone, Elsewhere)]
    public void It_is_on_while_the_copy_it_starts_is_there(string registered, bool gone, StartupTaskStatus status, string? other)
    {
        Assert.Equal(new StartupTaskState(status, other), StartupTask.StateOf(StartupTask.Xml(registered, User), Here, _ => gone));
    }

    [Fact]
    public void Without_a_task_it_is_off()
    {
        Assert.Equal(new StartupTaskState(StartupTaskStatus.Off), StartupTask.StateOf(null, Here, _ => false));
    }

    [Theory]
    [InlineData("<Priority>5</Priority>", "<Priority>7</Priority>", StartupTaskStatus.On)]
    [InlineData("<Enabled>true</Enabled>\r\n    <ExecutionTimeLimit>", "<Enabled>false</Enabled><ExecutionTimeLimit>", StartupTaskStatus.Changed)] // Disabled in Task Scheduler.
    [InlineData("<Enabled>true</Enabled>\r\n    <ExecutionTimeLimit>", "<ExecutionTimeLimit>", StartupTaskStatus.On)] // Windows may leave out a default.
    [InlineData("<Enabled>true</Enabled>\r\n      <UserId>", "<Enabled>false</Enabled><UserId>", StartupTaskStatus.Changed)] // The trigger.
    [InlineData("LogonTrigger", "BootTrigger", StartupTaskStatus.Changed)]
    [InlineData("HighestAvailable", "LeastPrivilege", StartupTaskStatus.Changed)]
    [InlineData("--startup", "--watchdog", StartupTaskStatus.Changed)]
    [InlineData(@"C:\Program Files\", @"%ProgramFiles%\", StartupTaskStatus.Changed)]
    [InlineData("</Task>", "", StartupTaskStatus.Unknown)]
    public void A_task_changed_in_Task_Scheduler_shows_what_it_does_now(string from, string to, StartupTaskStatus status)
    {
        string xml = StartupTask.Xml(Here, User).ReplaceLineEndings("\r\n");
        Assert.Contains(from, xml, StringComparison.Ordinal);

        Assert.Equal(status, StartupTask.StateOf(xml.Replace(from, to, StringComparison.Ordinal), Here, _ => false).Status);
    }

    private static XElement Task() => XElement.Parse(StartupTask.Xml(Here, User));
}

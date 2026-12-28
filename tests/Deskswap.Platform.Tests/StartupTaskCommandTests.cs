namespace Deskswap.Platform.Tests;

/// <summary>The command line that changes the scheduled task. Nothing here reaches Task Scheduler.</summary>
public class StartupTaskCommandTests
{
    private const string User = "S-1-5-21-1-2-3-1001";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_is_read_back_as_it_was_written(bool register)
    {
        var command = new StartupTaskCommand(register, User);
        Assert.True(StartupTaskCommand.TryParse(command.Arguments.Split(' '), out var read));
        Assert.Equal(command, read);
    }

    [Fact]
    public void Without_a_user_it_is_for_the_current_one()
    {
        Assert.True(StartupTaskCommand.TryParse(["--startup-task", "register"], out var command));
        Assert.Equal(Elevation.UserSid, command.UserSid);
    }

    [Theory]
    [InlineData("--startup-task")]
    [InlineData("--startup-task", "Register")]
    [InlineData("--startup-task", "register", "me")]
    [InlineData("--startup-task", "register", User, "more")]
    public void Anything_else_is_refused(params string[] args)
    {
        Assert.False(StartupTaskCommand.TryParse(args, out _));
    }

    [Fact]
    public void It_does_nothing_without_the_rights_or_for_someone_else()
    {
        var expected = Elevation.IsElevated ? StartupTaskExit.OtherAccount : StartupTaskExit.NotElevated;
        Assert.Equal(expected, new StartupTaskCommand(Register: true, User).Run(@"C:\Deskswap.exe", _ => { }));
    }
}

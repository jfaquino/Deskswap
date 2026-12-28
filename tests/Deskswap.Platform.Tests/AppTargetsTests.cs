namespace Deskswap.Platform.Tests;

/// <summary>Design §9: the executable a taskbar button's app starts, from its Start menu entry.</summary>
public class AppTargetsTests
{
    [Fact]
    public void File_Explorer_is_its_executable()
    {
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        Assert.Equal(expected, new AppTargets().Of("Microsoft.Windows.Explorer"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Deskswap.Tests.NoSuchApp")]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    [InlineData("C:\\Apps\\app.exe")]
    public void An_app_without_an_entry_that_starts_an_executable_has_none(string appId) => Assert.Null(new AppTargets().Of(appId));
}

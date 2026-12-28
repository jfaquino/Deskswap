using System.Security.AccessControl;

namespace Deskswap.Platform.Tests;

/// <summary>Design §6.4: whether programs with normal rights could replace the files Windows starts as administrator.</summary>
public sealed class FileTamperingTests
{
    [Theory]
    [InlineData("O:BAD:(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)", false, false)] // Program Files: users read and run.
    [InlineData("O:BAD:(A;OICI;FA;;;BA)(A;OICIIO;FA;;;CO)", false, false)] // Only for what is made inside.
    [InlineData("O:BAD:(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;AU)", false, true)] // A folder made in the root of a drive.
    [InlineData("O:BAD:(A;OICI;FA;;;BA)(A;;GW;;;BU)", false, true)]
    [InlineData("O:S-1-5-21-1-2-3-1001D:(A;OICI;FA;;;BA)", false, true)] // Its owner can change the permissions.
    [InlineData("O:BAD:(A;;FA;;;BA)(A;;0x4;;;AU)(A;OICIIO;0x1301bf;;;AU)", true, false)] // The root of a drive: folders can be added.
    [InlineData("O:BAD:(A;;FA;;;BA)(A;;0x4;;;AU)", false, true)]
    [InlineData("O:BAD:(A;;FA;;;BA)(A;;SD;;;BU)", true, true)] // The folder could be moved and another put in its place.
    public void Only_accounts_with_full_rights_may_write(string permissions, bool folderAbove, bool open)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(permissions);
        Assert.Equal(open, FileTampering.IsOpen(security, folderAbove));
    }

    [Fact]
    public void Windows_own_programs_are_safe_and_the_users_are_not()
    {
        Assert.False(FileTampering.IsPossible(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe")));

        string folder = Directory.CreateTempSubdirectory("deskswap ").FullName;
        try
        {
            Assert.True(FileTampering.IsPossible(Path.Combine(folder, "Deskswap.exe")));
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    [Theory]
    [InlineData(@"\\server\share\Deskswap.exe")]
    [InlineData(@"C:\No such folder\Deskswap.exe")]
    public void What_cannot_be_checked_is_not_safe(string executable)
    {
        Assert.True(FileTampering.IsPossible(executable));
    }
}

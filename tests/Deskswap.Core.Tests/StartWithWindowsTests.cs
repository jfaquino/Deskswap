namespace Deskswap.Core.Tests;

/// <summary>m4-plan §2.5: the Run command, Windows' own switch for it, the stale-path rule and the one-time offer.</summary>
public class StartWithWindowsTests
{
    private const string Here = @"C:\Program Files\Deskswap\Deskswap.exe";
    private const string Elsewhere = @"D:\Portable apps\Deskswap.exe";

    [Fact]
    public void The_command_quotes_the_path()
    {
        Assert.Equal(@"""C:\Program Files\Deskswap\Deskswap.exe"" --startup", StartWithWindows.Command(Here));
    }

    [Theory]
    [InlineData("Deskswap.exe")]
    [InlineData(@"C:\a""b\Deskswap.exe")]
    public void A_path_that_cannot_be_registered_is_refused(string path)
    {
        Assert.Throws<ArgumentException>(() => StartWithWindows.Command(path));
    }

    [Theory]
    [InlineData(Here)]
    [InlineData(@"\\server\share\Ñandú & co\Deskswap.exe")]
    public void The_path_is_read_back(string path)
    {
        Assert.True(StartWithWindows.TryReadCommand(StartWithWindows.Command(path), out var read));
        Assert.Equal(path, read);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\" --startup")]
    [InlineData("\"\" --startup")]
    [InlineData(@"C:\Apps\Deskswap.exe --startup")]
    [InlineData(@"""C:\Apps\Deskswap.exe""")]
    [InlineData(@"""C:\Apps\Deskswap.exe"" --startup --more")]
    [InlineData(@"""Deskswap.exe"" --startup")]
    [InlineData(@"""C:\Apps\run.exe"" ""C:\Apps\Deskswap.exe"" --startup")]
    public void A_command_written_another_way_is_not_read(string? command)
    {
        Assert.False(StartWithWindows.TryReadCommand(command, out _));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(new byte[0], false)]
    [InlineData(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 3, 0, 0, 0, 0x10, 0x2F, 0x5A, 0x11, 0x3C, 0x78, 0xDB, 1 }, true)]
    [InlineData(new byte[] { 7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    public void Windows_own_switch_is_the_first_byte(byte[]? approval, bool off)
    {
        Assert.Equal(off, StartWithWindows.IsOffInWindows(approval));
    }

    [Fact]
    public void Without_a_command_it_is_off_whatever_Windows_remembers()
    {
        Assert.Equal(new StartupState(StartupStatus.Off), StartWithWindows.StateOf(null, [3], Here));
    }

    [Theory]
    [InlineData(Here, null, StartupStatus.On, null)]
    [InlineData(@"c:\program files\DESKSWAP\deskswap.exe", null, StartupStatus.On, null)]
    [InlineData(Here, new byte[] { 3 }, StartupStatus.OffInWindows, null)]
    [InlineData(Elsewhere, null, StartupStatus.On, Elsewhere)]
    [InlineData(Elsewhere, new byte[] { 3 }, StartupStatus.OffInWindows, Elsewhere)]
    public void A_command_is_on_unless_Windows_has_it_off(string path, byte[]? approval, StartupStatus status, string? other)
    {
        Assert.Equal(new StartupState(status, other), StartWithWindows.StateOf(StartWithWindows.Command(path), approval, Here));
    }

    [Fact]
    public void A_command_edited_by_hand_still_counts_as_on()
    {
        Assert.Equal(new StartupState(StartupStatus.On), StartWithWindows.StateOf(@"C:\Apps\Deskswap.exe", null, Here));
    }

    [Theory]
    [InlineData(Elsewhere, true, true)]
    [InlineData(Elsewhere, false, false)] // Another copy that works: a development build beside an installed one.
    [InlineData(Here, true, false)]
    public void A_path_is_stale_only_if_it_is_another_copy_that_is_gone(string registered, bool gone, bool stale)
    {
        Assert.Equal(stale, StartWithWindows.IsStale(StartWithWindows.Command(registered), Here, _ => gone));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(@"D:\Portable\Deskswap.exe")]
    public void Nothing_registered_or_edited_by_hand_is_never_stale(string? command)
    {
        Assert.False(StartWithWindows.IsStale(command, Here, _ => true));
    }

    [Theory]
    [InlineData(StartupOffer.NotYet, StartupStatus.Off, false, true)]
    [InlineData(StartupOffer.NotYet, StartupStatus.Off, true, false)]
    [InlineData(StartupOffer.NotYet, StartupStatus.On, false, false)]
    [InlineData(StartupOffer.NotYet, StartupStatus.OffInWindows, false, false)]
    [InlineData(StartupOffer.InTray, StartupStatus.Off, false, false)]
    [InlineData(StartupOffer.Done, StartupStatus.Off, false, false)]
    public void The_tray_offers_it_once(StartupOffer offer, StartupStatus status, bool startedByWindows, bool expected)
    {
        Assert.Equal(expected, StartWithWindows.ShouldOfferInTray(offer, status, startedByWindows));
    }

    [Theory]
    [InlineData(StartupOffer.NotYet, StartupStatus.Off, true)]
    [InlineData(StartupOffer.InTray, StartupStatus.Off, true)]
    [InlineData(StartupOffer.InTray, StartupStatus.On, false)]
    [InlineData(StartupOffer.InTray, StartupStatus.OffInWindows, false)]
    [InlineData(StartupOffer.Done, StartupStatus.Off, false)]
    public void Settings_offers_it_once_even_after_the_tray_did(StartupOffer offer, StartupStatus status, bool expected)
    {
        Assert.Equal(expected, StartWithWindows.ShouldOfferInSettings(offer, status));
    }
}

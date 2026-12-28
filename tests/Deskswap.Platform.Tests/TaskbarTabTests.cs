using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>Design §6.5: the window behind the overview button. The windows here are the test's own and never shown.</summary>
public sealed unsafe class TaskbarTabTests : IDisposable
{
    private readonly string _title = $"Deskswap test {Guid.NewGuid():N}";
    private readonly HWND _window;

    public TaskbarTabTests()
    {
        _window = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_NOACTIVATE, "STATIC", _title, WINDOW_STYLE.WS_POPUP, -32000, -32000, 8, 8, HWND.Null, null, null, null);
        Assert.False(_window.IsNull);
    }

    public void Dispose() => PInvoke.DestroyWindow(_window);

    [Theory]
    [InlineData(0x0112, 0xF120, 0, TaskbarTabSignal.Clicked)] // WM_SYSCOMMAND, SC_RESTORE
    [InlineData(0x0112, 0xF122, 0, TaskbarTabSignal.Clicked)] // Windows uses the low four bits itself.
    [InlineData(0x0112, 0xF020, 0, TaskbarTabSignal.Clicked)] // SC_MINIMIZE: Windows took it for the window in front.
    [InlineData(0x0112, 0xF060, 0, TaskbarTabSignal.None)] // SC_CLOSE
    [InlineData(0x0006, 1, 0, TaskbarTabSignal.Activated)] // WM_ACTIVATE
    [InlineData(0x0006, 0x200001, 0, TaskbarTabSignal.Activated)] // The same, minimized.
    [InlineData(0x0006, 0x200000, 0, TaskbarTabSignal.None)] // It lost the keyboard.
    [InlineData(0x0006, 1, 1234, TaskbarTabSignal.None)] // Passed on by another window of Deskswap's, such as the overview.
    [InlineData(0x0013, 0, 0, TaskbarTabSignal.OpenAsked)] // WM_QUERYOPEN
    [InlineData(0x0010, 0, 0, TaskbarTabSignal.CloseAsked)] // WM_CLOSE
    [InlineData(0x000F, 0, 0, TaskbarTabSignal.None)]
    public void Messages_say_what_happened_to_the_button(int message, int wParam, int lParam, TaskbarTabSignal expected) =>
        Assert.Equal(expected, TaskbarTab.Read(message, wParam, lParam));

    [Fact]
    public void A_new_taskbar_is_recognized() =>
        Assert.Equal(TaskbarTabSignal.TaskbarCreated, TaskbarTab.Read((int)PInvoke.RegisterWindowMessage("TaskbarCreated"), 0, 0));

    [Fact]
    public void A_windows_own_id_wins_over_its_programs_until_it_is_cleared()
    {
        Assert.True(TaskbarIdentity.Set(_window, OverviewButton.AppId, new TaskbarRelaunch("\"C:\\Deskswap.exe\" --overview", "Overview", "C:\\Overview.ico,0")));
        Assert.Equal(OverviewButton.AppId, ReadId());

        TaskbarIdentity.Clear(_window);
        Assert.NotEqual(OverviewButton.AppId, ReadId());
    }

    [Fact]
    public void A_message_reaches_the_window_with_its_title_only()
    {
        var message = new InstanceMessage($"Deskswap.Tests.{_title}", _title);
        Assert.True(message.Allow(_window));
        Assert.True(message.Send());

        Assert.True(PInvoke.PeekMessage(out var received, _window, 0xC000, 0xFFFF, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE));
        Assert.True(message.Is((int)received.message));
        Assert.False(message.Is(0x0112));
        Assert.False(new InstanceMessage($"Deskswap.Tests.{_title}", "no such window " + _title).Send());
    }

    private string? ReadId()
    {
        Assert.True(WindowInspector.TryGetId((nint)_window.Value, out var id));
        return new AppIds().Of(id);
    }
}

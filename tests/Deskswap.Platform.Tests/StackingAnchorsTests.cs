using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>
/// Design §3.3: a desktop's windows come back on top, in the order they were stacked. The windows here are the test's
/// own, off screen; with the same thread the requests run at once, so this checks where each window goes, while
/// tools/Deskswap.CaptureBench (<c>stack</c>) checks the same with busy windows of other processes.
/// </summary>
public sealed unsafe class StackingAnchorsTests : IDisposable
{
    private readonly List<HWND> _windows = [];

    [Fact]
    public void Shows_hidden_windows_on_top_in_the_given_order()
    {
        var ids = Enumerable.Range(0, 5).Select(_ => CreateHidden()).ToList();
        int[] bottomMostFirst = [3, 0, 4, 1, 2];
        using var anchors = new StackingAnchors();

        int shown = anchors.Show([.. bottomMostFirst.Select(i => ids[i])]);

        Assert.Equal(5, shown);
        Assert.All(ids, id => Assert.True(WindowInspector.IsVisible((nint)id.Handle)));
        Assert.Equal(bottomMostFirst.Reverse().Select(i => (nint)ids[i].Handle), TopMostFirst(ids));
    }

    [Fact]
    public void Showing_again_in_another_order_restacks_them()
    {
        var ids = Enumerable.Range(0, 3).Select(_ => CreateHidden()).ToList();
        using var anchors = new StackingAnchors();
        anchors.Show(ids);
        foreach (var id in ids)
        {
            PInvoke.SetWindowPos(new HWND((nint)id.Handle), HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW
                | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }

        anchors.Show([ids[2], ids[1], ids[0]]);

        Assert.Equal([(nint)ids[0].Handle, (nint)ids[1].Handle, (nint)ids[2].Handle], TopMostFirst(ids));
    }

    [Fact]
    public void Windows_asked_for_one_by_one_in_another_order_still_stack_as_placed()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => CreateHidden()).ToList();
        int[] bottomMostFirst = [2, 0, 3, 1];
        using var anchors = new StackingAnchors();
        anchors.Place([.. bottomMostFirst.Select(i => ids[i])]);

        foreach (var id in ids) // Taskbar order, not stacking order (design §9).
        {
            Assert.True(anchors.Post(id));
        }

        Assert.Equal(bottomMostFirst.Reverse().Select(i => (nint)ids[i].Handle), TopMostFirst(ids));
    }

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            PInvoke.DestroyWindow(window);
        }
    }

    private static List<nint> TopMostFirst(List<WindowId> ids)
    {
        var ours = ids.Select(id => (nint)id.Handle).ToHashSet();
        return [.. WindowInspector.EnumerateTopLevel().Where(ours.Contains)];
    }

    private WindowId CreateHidden()
    {
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
            "STATIC",
            "Deskswap stacking test",
            WINDOW_STYLE.WS_POPUP,
            -32000,
            -32000,
            8,
            8,
            HWND.Null,
            null,
            null,
            null);
        Assert.False(hwnd.IsNull);
        _windows.Add(hwnd);
        Assert.True(WindowInspector.TryGetId((nint)hwnd.Value, out var id));
        return id;
    }
}

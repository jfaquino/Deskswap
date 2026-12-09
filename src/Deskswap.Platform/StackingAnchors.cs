using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>
/// Shows other apps' windows on top, stacked in a given order, without waiting for any of them (design §3.3, §12).
/// </summary>
/// <remarks>
/// <para>
/// Showing a window synchronously waits until its app has handled the move (a busy browser takes 5–10 ms), and
/// asynchronous requests land in whatever order the apps get to them, so the stacking order would come out wrong.
/// Instead, Deskswap stacks hidden windows of its own at the top first (its own windows, so that never waits), and asks
/// each window, asynchronously, to go right below its own anchor. Where each window lands then doesn't depend on which
/// app is first, so every app shows its window in parallel and the order is still exact.
/// </para>
/// <para>
/// The anchors are never shown. Create and use this class on one thread (the UI thread).
/// </para>
/// </remarks>
public sealed class StackingAnchors : IDisposable
{
    private const SET_WINDOW_POS_FLAGS Keep = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
        | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER;

    private readonly List<HWND> _anchors = [];
    private bool _disposed;

    /// <summary>
    /// Shows windows on top of all others without activating them, in the given order (the last one ends up in front),
    /// without waiting for their apps. Each app shows its window when it gets to it, usually within a few ms; a window
    /// of an app that isn't responding comes up when the app recovers.
    /// </summary>
    /// <param name="bottomMostFirst">The windows, bottom-most first.</param>
    /// <returns>The number of windows asked to show.</returns>
    public int Show(IReadOnlyList<WindowId> bottomMostFirst)
    {
        ArgumentNullException.ThrowIfNull(bottomMostFirst);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (bottomMostFirst.Count == 0)
        {
            return 0;
        }

        // A window that can't be anchored (no anchor could be made) is shown the asynchronous way, on top.
        int anchored = Math.Min(bottomMostFirst.Count, EnsureAnchors(bottomMostFirst.Count));

        // Anchor i (0 = top) goes i places from the top, so that the anchors stand in the order the windows will.
        var above = HWND.Null; // HWND_TOP
        for (int i = 0; i < anchored; i++)
        {
            PInvoke.SetWindowPos(_anchors[i], above, 0, 0, 0, 0, Keep);
            above = _anchors[i];
        }

        int shown = 0;
        for (int i = 0; i < bottomMostFirst.Count; i++)
        {
            var window = bottomMostFirst[bottomMostFirst.Count - 1 - i]; // Top-most first, to pair with anchor i.
            var hwnd = new HWND((nint)window.Handle);

            // Going below one of Deskswap's (non-topmost) windows would take a topmost window out of the topmost band.
            var insertAfter = i < anchored && !IsTopmost(hwnd) ? _anchors[i] : HWND.Null;
            shown += PInvoke.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, Keep | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS) ? 1 : 0;
        }

        return shown;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var anchor in _anchors)
        {
            PInvoke.DestroyWindow(anchor);
        }

        _anchors.Clear();
    }

    private static bool IsTopmost(HWND hwnd) =>
        ((WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE)).HasFlag(WINDOW_EX_STYLE.WS_EX_TOPMOST);

    /// <summary>Makes sure there are at least <paramref name="count"/> anchors.</summary>
    /// <returns>How many anchors there are.</returns>
    private unsafe int EnsureAnchors(int count)
    {
        while (_anchors.Count < count)
        {
            // A plain system class: never shown, never activated, left out of the taskbar and Alt+Tab.
            var anchor = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
                "STATIC",
                null,
                WINDOW_STYLE.WS_POPUP,
                0,
                0,
                0,
                0,
                HWND.Null,
                null,
                null,
                null);
            if (anchor.IsNull)
            {
                break;
            }

            _anchors.Add(anchor);
        }

        return _anchors.Count;
    }
}

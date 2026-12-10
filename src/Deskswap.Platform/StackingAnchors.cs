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
/// app is first, or on when it is asked: all at once, or one after another in taskbar order (design §9), the order is
/// still exact.
/// </para>
/// <para>
/// The anchors are never shown. Create and use this class on one thread (the UI thread); only the static
/// <see cref="Post(WindowId, nint)"/> may be called from another (<see cref="ShowChain"/>).
/// </para>
/// </remarks>
public sealed class StackingAnchors : IDisposable
{
    private const SET_WINDOW_POS_FLAGS Keep = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
        | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER;

    private readonly List<HWND> _anchors = [];
    private readonly Dictionary<WindowId, HWND> _anchorOf = [];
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
        Place(bottomMostFirst);
        return bottomMostFirst.Count(Post);
    }

    /// <summary>
    /// Marks where each window will go: stacks Deskswap's own anchors at the top, one per window, in the order the
    /// windows will stand. Nothing waits. Then <see cref="Post"/> each window, in any order and at any time until the
    /// next call: it lands below its own anchor, so the stacking order is exact whatever order they land in.
    /// </summary>
    /// <param name="bottomMostFirst">The windows, bottom-most first (the last one ends up in front).</param>
    public void Place(IReadOnlyList<WindowId> bottomMostFirst)
    {
        ArgumentNullException.ThrowIfNull(bottomMostFirst);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _anchorOf.Clear();
        if (bottomMostFirst.Count == 0)
        {
            return;
        }

        // A window that can't be anchored (no anchor could be made) is shown the asynchronous way, on top.
        int anchored = Math.Min(bottomMostFirst.Count, EnsureAnchors(bottomMostFirst.Count));

        // Anchor i (0 = top) goes i places from the top, so that the anchors stand in the order the windows will.
        var above = HWND.Null; // HWND_TOP
        for (int i = 0; i < anchored; i++)
        {
            PInvoke.SetWindowPos(_anchors[i], above, 0, 0, 0, 0, Keep);
            above = _anchors[i];
            _anchorOf[bottomMostFirst[bottomMostFirst.Count - 1 - i]] = _anchors[i]; // Top-most first.
        }
    }

    /// <summary>
    /// Asks a window placed by the last <see cref="Place"/> to show, below its anchor, without activating it and
    /// without waiting for its app.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> if the request was posted.</returns>
    public bool Post(WindowId window)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Post(window, AnchorOf(window));
    }

    /// <summary>Gets the anchor the last <see cref="Place"/> set for a window, to pass to <see cref="Post(WindowId, nint)"/>.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The anchor's handle; 0 if the window has none (it goes on top).</returns>
    public unsafe nint AnchorOf(WindowId window) => _anchorOf.TryGetValue(window, out var anchor) ? (nint)anchor.Value : 0;

    /// <summary>
    /// Asks a window to show, right below a given anchor (or on top), without activating it and without waiting for its
    /// app. Safe on any thread, as long as the anchor stays where it was placed until the window lands.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="anchor">The anchor from <see cref="AnchorOf"/>; 0 for the top.</param>
    /// <returns><see langword="true"/> if the request was posted.</returns>
    public static bool Post(WindowId window, nint anchor)
    {
        var hwnd = new HWND((nint)window.Handle);

        // Going below one of Deskswap's (non-topmost) windows would take a topmost window out of the topmost band.
        var insertAfter = anchor != 0 && !IsTopmost(hwnd) ? new HWND(anchor) : HWND.Null;
        return PInvoke.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, Keep | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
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
        _anchorOf.Clear();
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

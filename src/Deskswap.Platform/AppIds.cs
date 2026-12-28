using System.Runtime.InteropServices;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Deskswap.Platform;

/// <summary>
/// Finds the app a window's taskbar button stands for, the way the taskbar groups buttons (design §9): the window's own
/// AppUserModelID; else its package's, for a Store app's frame the hosted app's; else its executable's path. An ID an
/// app sets for its whole process (<c>SetCurrentProcessExplicitAppUserModelID</c>) can't be read: such a window gets
/// its executable's path, which <see cref="TaskbarButtons"/> matches to the button that starts it. Not thread-safe.
/// </summary>
/// <remarks>
/// A Store app's frame (<c>ApplicationFrameWindow</c>) shows up a moment before the app it hosts, and loses it again
/// while the app is suspended. Until its hosted app has been found, its id is <c>ApplicationFrameHost.exe</c>'s path
/// and it is <em>unsettled</em> (<see cref="IsSettled"/>): <see cref="Of"/> keeps answering that from its cache, so a
/// switch never waits on reading it again, and <see cref="Settle"/>, called away from switches, looks again.
/// </remarks>
public sealed class AppIds
{
    private readonly Dictionary<WindowId, string?> _byWindow = [];
    private readonly Dictionary<(int ProcessId, long StartTicks), string?> _byProcess = [];

    /// <summary>Store frames whose hosted app hasn't been found yet.</summary>
    private readonly HashSet<WindowId> _unsettled = [];

    /// <summary>Gets the app a window's taskbar button stands for. Read once per window, then cached.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The AppUserModelID or executable path; <see langword="null"/> if neither could be read.</returns>
    public string? Of(WindowId window)
    {
        if (!_byWindow.TryGetValue(window, out string? id))
        {
            id = _byWindow[window] = Read(window);
        }

        return id;
    }

    /// <summary>
    /// Gets a value indicating whether a window's app is known for good: <see langword="false"/> for a Store frame
    /// read before its hosted app was there (its id is the frame host's path for now).
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> unless the window is an unsettled Store frame.</returns>
    public bool IsSettled(WindowId window) => !_unsettled.Contains(window);

    /// <summary>
    /// Gets a window's app, reading an unsettled Store frame's hosted app again. Not for the switch path: it reads the
    /// window each time while the frame is unsettled.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>The AppUserModelID or executable path; <see langword="null"/> if neither could be read.</returns>
    public string? Settle(WindowId window)
    {
        if (_unsettled.Contains(window))
        {
            _byWindow.Remove(window);
        }

        return Of(window);
    }

    /// <summary>Forgets the windows not in a set (they closed), to keep the cache small.</summary>
    /// <param name="windows">The windows still followed.</param>
    public void Retain(IReadOnlySet<WindowId> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        foreach (var gone in _byWindow.Keys.Where(w => !windows.Contains(w)).ToList())
        {
            _byWindow.Remove(gone);
        }

        _unsettled.IntersectWith(windows);

        var processes = windows.Select(w => (w.ProcessId, w.ProcessStartTicks)).ToHashSet();
        foreach (var gone in _byProcess.Keys.Where(p => !processes.Contains(p)).ToList())
        {
            _byProcess.Remove(gone);
        }
    }

    private string? Read(WindowId window)
    {
        nint handle = (nint)window.Handle;
        if (WindowProperty(handle) is { } own)
        {
            _unsettled.Remove(window);
            return own;
        }

        if (WindowInspector.GetClassName(handle) == "ApplicationFrameWindow")
        {
            if (Hosted(handle) is { } hosted)
            {
                _unsettled.Remove(window);
                return hosted;
            }

            _unsettled.Add(window);
        }

        return OfProcess(window.ProcessId, window.ProcessStartTicks);
    }

    private string? OfProcess(int processId, long startTicks)
    {
        if (!_byProcess.TryGetValue((processId, startTicks), out string? id))
        {
            id = _byProcess[(processId, startTicks)] = ProcessInfo.TryGetPackagedAppId((uint)processId) ?? ProcessInfo.TryGetImagePath((uint)processId);
        }

        return id;
    }

    /// <summary>A Store app's window is a frame of ApplicationFrameHost; its button is the hosted app's.</summary>
    private static string? Hosted(nint window)
    {
        var core = PInvoke.FindWindowEx(new HWND(window), HWND.Null, "Windows.UI.Core.CoreWindow", null);
        return !core.IsNull && PInvoke.GetWindowThreadProcessId(core, out uint processId) != 0
            ? ProcessInfo.TryGetPackagedAppId(processId)
            : null;
    }

    /// <summary>The window's own AppUserModelID, if its app set one (<c>SHGetPropertyStoreForWindow</c>).</summary>
    private static unsafe string? WindowProperty(nint window)
    {
        if (PInvoke.SHGetPropertyStoreForWindow(new HWND(window), out IPropertyStore? store).Failed || store is null)
        {
            return null;
        }

        try
        {
            var key = PInvoke.PKEY_AppUserModel_ID;
            store.GetValue(&key, out PROPVARIANT value);
            try
            {
                if (PInvoke.PropVariantToStringAlloc(value, out PWSTR text).Failed)
                {
                    return null;
                }

                try
                {
                    return text.ToString() is { Length: > 0 } id ? id : null;
                }
                finally
                {
                    Marshal.FreeCoTaskMem((nint)text.Value);
                }
            }
            finally
            {
                PInvoke.PropVariantClear(ref value);
            }
        }
        catch (COMException)
        {
            return null; // The window went away, or its app's store refused: fall back to the process.
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }
}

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
/// its executable's path, which <see cref="TaskbarButtons"/> may still match by elimination. Not thread-safe.
/// </summary>
public sealed class AppIds
{
    private readonly Dictionary<WindowId, string?> _byWindow = [];
    private readonly Dictionary<(int ProcessId, long StartTicks), string?> _byProcess = [];

    /// <summary>Gets the app a window's taskbar button stands for.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The AppUserModelID or executable path; <see langword="null"/> if neither could be read.</returns>
    public string? Of(WindowId window)
    {
        if (!_byWindow.TryGetValue(window, out string? id))
        {
            id = _byWindow[window] = WindowProperty((nint)window.Handle) ?? Hosted((nint)window.Handle) ?? OfProcess(window.ProcessId, window.ProcessStartTicks);
        }

        return id;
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

        var processes = windows.Select(w => (w.ProcessId, w.ProcessStartTicks)).ToHashSet();
        foreach (var gone in _byProcess.Keys.Where(p => !processes.Contains(p)).ToList())
        {
            _byProcess.Remove(gone);
        }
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
        if (WindowInspector.GetClassName(window) != "ApplicationFrameWindow")
        {
            return null;
        }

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

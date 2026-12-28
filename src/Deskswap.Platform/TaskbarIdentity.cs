using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Deskswap.Platform;

/// <summary>What a window's pinned taskbar button starts while its app isn't running.</summary>
/// <param name="Command">The command line, with the program in quotes.</param>
/// <param name="Name">The name Windows shows for the button.</param>
/// <param name="Icon">Where its icon is: a file, a comma and an index.</param>
public sealed record TaskbarRelaunch(string Command, string Name, string Icon);

/// <summary>
/// Gives one of Deskswap's own windows a taskbar button of its own: the window's AppUserModelID wins over the one of its
/// process (<c>SHGetPropertyStoreForWindow</c>, documented).
/// </summary>
public static class TaskbarIdentity
{
    /// <summary>Sets a window's identity on the taskbar.</summary>
    /// <param name="window">A window of this process.</param>
    /// <param name="appId">Its AppUserModelID.</param>
    /// <param name="relaunch">What its pin starts, or <see langword="null"/>.</param>
    /// <returns><see langword="false"/> if Windows refused.</returns>
    public static bool Set(nint window, string appId, TaskbarRelaunch? relaunch = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(appId);
        return Write(window, store =>
        {
            if (relaunch is not null)
            {
                SetText(store, PInvoke.PKEY_AppUserModel_RelaunchCommand, relaunch.Command);
                SetText(store, PInvoke.PKEY_AppUserModel_RelaunchDisplayNameResource, relaunch.Name);
                SetText(store, PInvoke.PKEY_AppUserModel_RelaunchIconResource, relaunch.Icon);
            }

            SetText(store, PInvoke.PKEY_AppUserModel_ID, appId); // Last: the taskbar reads the others when it changes.
        });
    }

    /// <summary>Removes the identity. Windows asks for that before the window is destroyed, or what it holds leaks.</summary>
    /// <param name="window">The window.</param>
    public static void Clear(nint window) => Write(window, store =>
    {
        SetText(store, PInvoke.PKEY_AppUserModel_RelaunchCommand, null);
        SetText(store, PInvoke.PKEY_AppUserModel_RelaunchDisplayNameResource, null);
        SetText(store, PInvoke.PKEY_AppUserModel_RelaunchIconResource, null);
        SetText(store, PInvoke.PKEY_AppUserModel_ID, null);
    });

    private static bool Write(nint window, Action<IPropertyStore> write)
    {
        if (PInvoke.SHGetPropertyStoreForWindow(new HWND(window), out IPropertyStore? store).Failed || store is null)
        {
            return false;
        }

        try
        {
            write(store);
            return true;
        }
        catch (COMException)
        {
            return false; // The window is going away.
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static unsafe void SetText(IPropertyStore store, PROPERTYKEY key, string? text)
    {
        var value = default(PROPVARIANT); // VT_EMPTY removes the property.
        if (text is not null)
        {
            value.Anonymous.Anonymous.vt = VARENUM.VT_LPWSTR;
            value.Anonymous.Anonymous.Anonymous.pwszVal = new PWSTR((char*)Marshal.StringToCoTaskMemUni(text));
        }

        try
        {
            store.SetValue(&key, in value);
        }
        finally
        {
            PInvoke.PropVariantClear(ref value); // The store made its own copy.
        }
    }
}

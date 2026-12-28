using System.ComponentModel;
using System.Diagnostics;

namespace Deskswap.App;

/// <summary>Opens pages of Windows' Settings.</summary>
internal static class WindowsSettingsPage
{
    /// <summary>The apps that start with Windows.</summary>
    public const string StartupApps = "ms-settings:startupapps";

    /// <summary>The taskbar's settings, where Task View's button can be hidden.</summary>
    public const string Taskbar = "ms-settings:taskbar";

    /// <summary>Opens a page.</summary>
    /// <param name="page">Its address.</param>
    public static void Open(string page)
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            Log.Error($"Could not open Windows' settings page {page}.", ex);
        }
    }
}

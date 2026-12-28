using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Deskswap.Platform;

/// <summary>
/// Finds the executable an AppUserModelID stands for, from the app's entry in Windows' Applications folder
/// (<c>shell:AppsFolder</c>: the Start menu's shortcuts, by their IDs). It tells which app a taskbar button belongs to
/// when its windows' ID can't be read (design §9). Not thread-safe.
/// </summary>
/// <remarks>
/// A few milliseconds per app, so it is not for the UI thread or a switch. What was found is cached; an app not found
/// is looked up again next time, since it may add its shortcut later.
/// </remarks>
public sealed class AppTargets
{
    /// <summary>File Explorer's ID. Its entry names a shell folder, not its executable.</summary>
    private const string ExplorerId = "Microsoft.Windows.Explorer";

    private readonly Dictionary<string, string> _found = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the executable an app's Start menu entry starts.</summary>
    /// <param name="appId">The app's AppUserModelID.</param>
    /// <returns>
    /// The executable's full path; <see langword="null"/> if the app has no entry, or the entry starts no executable
    /// (Store apps, whose windows' ID can be read anyway).
    /// </returns>
    public string? Of(string appId)
    {
        ArgumentNullException.ThrowIfNull(appId);
        if (appId.Length == 0 || appId.Contains('\\', StringComparison.Ordinal) || appId.Contains('!', StringComparison.Ordinal))
        {
            return null; // A path, or a Store app.
        }

        if (string.Equals(appId, ExplorerId, StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        }

        if (!_found.TryGetValue(appId, out string? target) && (target = Read(appId)) is not null)
        {
            _found[appId] = target;
        }

        return target;
    }

    private static unsafe string? Read(string appId)
    {
        var itemId = typeof(IShellItem2).GUID;
        object? found;
        fixed (char* name = $@"shell:AppsFolder\{appId}")
        {
            if (PInvoke.SHCreateItemFromParsingName(name, null, &itemId, out found).Failed || found is null)
            {
                return null;
            }
        }

        PWSTR text = default;
        try
        {
            var key = PInvoke.PKEY_Link_TargetParsingPath;
            ((IShellItem2)found).GetString(&key, &text);
            string target = text.ToString();
            return Path.IsPathFullyQualified(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null;
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or InvalidCastException)
        {
            return null; // The entry has no target (the runtime turns some of the shell's error codes into these types).
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)text.Value);
            Marshal.ReleaseComObject(found);
        }
    }
}

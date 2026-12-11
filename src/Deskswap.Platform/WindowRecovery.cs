using System.Diagnostics;
using System.Globalization;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>Shows windows left hidden by a previous run (design §8, steps 2 and 3).</summary>
public static class WindowRecovery
{
    /// <summary>
    /// Shows every journaled window that still exists (same handle, same process instance) and clears the journal.
    /// </summary>
    /// <param name="journal">The journal.</param>
    /// <returns>The number of windows shown.</returns>
    public static int RestoreAll(HiddenWindowJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var startTimes = new Dictionary<uint, long>();
        var hidden = journal.Entries
            .Where(e => WindowInspector.IsAlive(e.Window, startTimes) && !WindowInspector.IsVisible((nint)e.Handle))
            .Select(e => e.Window)
            .ToList();

        // On top, so the user actually sees them come back. No order was recorded by this process; the current
        // z-order of hidden windows is the best guess, with owned windows (dialogs) above their owner (design §7).
        var ownerOf = new Dictionary<WindowId, WindowId>();
        foreach (var window in hidden)
        {
            nint owner = WindowInspector.RootOwnerOf((nint)window.Handle);
            if (owner != 0 && WindowInspector.TryGetId(owner, out var id, startTimes))
            {
                ownerOf[window] = id;
            }
        }

        var bottomMostFirst = OwnedWindows.StackAboveOwners([.. WindowOperations.TopMostFirst(hidden).Reverse()], ownerOf);
        int restored = WindowOperations.ShowStacked(bottomMostFirst);
        journal.Clear();
        return restored;
    }
}

/// <summary>
/// A helper process that outlives Deskswap: when Deskswap exits, it shows any window still in the journal. On a
/// clean exit the journal is already empty, so it does nothing.
/// </summary>
public static class Watchdog
{
    /// <summary>The command-line switch that starts the executable in watchdog mode.</summary>
    public const string Switch = "--watchdog";

    /// <summary>Starts the watchdog for the current process.</summary>
    /// <param name="executablePath">The Deskswap executable.</param>
    /// <param name="journalPath">The journal file to recover from.</param>
    /// <returns>The watchdog process, or <see langword="null"/> if it could not be started.</returns>
    public static Process? Start(string executablePath, string journalPath)
    {
        var startInfo = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(Switch);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(journalPath);
        return Process.Start(startInfo);
    }

    /// <summary>Waits for the watched process to exit, then restores journaled windows.</summary>
    /// <param name="watchedProcessId">The Deskswap process to watch.</param>
    /// <param name="journalPath">The journal file.</param>
    /// <returns>The number of windows restored.</returns>
    public static int Run(int watchedProcessId, string journalPath)
    {
        try
        {
            using var watched = Process.GetProcessById(watchedProcessId);
            watched.WaitForExit();
        }
        catch (ArgumentException)
        {
            // Already gone: recover right away.
        }

        using var journal = new HiddenWindowJournal(journalPath);
        return WindowRecovery.RestoreAll(journal);
    }
}

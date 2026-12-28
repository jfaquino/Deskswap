namespace Deskswap.Core;

/// <summary>A window of the saved layout, waiting for its app to open it again (design §5.3).</summary>
/// <param name="SavedAs">Its id when it was saved. Nothing alive has it after a reboot; it only tells entries apart.</param>
/// <param name="Desktop">The desktop it was on, or <see langword="null"/> if it was pinned.</param>
/// <param name="Fingerprint">What it was, and the monitor and placement it was last seen with.</param>
public sealed record RestoreEntry(WindowId SavedAs, DesktopId? Desktop, WindowFingerprint Fingerprint)
{
    /// <summary>Gets a value indicating whether the window was pinned, on its fingerprint's monitor (design §3.6).</summary>
    public bool IsPinned => Desktop is null;
}

/// <summary>An open window, as <see cref="RestoreMatcher.Update"/> needs it.</summary>
/// <param name="Id">The window.</param>
/// <param name="Fingerprint">What it is now. Its monitor and placement aren't used.</param>
/// <param name="IsAppKnown">
/// <see langword="false"/> while a Store app's frame doesn't host its app yet, so the app id is only the frame host's.
/// The matcher waits up to <see cref="RestoreMatcher.AppWait"/> for it.
/// </param>
public sealed record RestoreWindow(WindowId Id, WindowFingerprint Fingerprint, bool IsAppKnown = true);

/// <summary>A window whose match changed.</summary>
/// <param name="Window">The window.</param>
/// <param name="Entry">
/// The entry it is matched to now; <see langword="null"/> if it lost the one it had to a window that fits it better, and
/// belongs where it would have gone without a match.
/// </param>
public sealed record RestoreMatch(WindowId Window, RestoreEntry? Entry);

/// <summary>How a restore is going, for the log (m4-plan §2.1.3).</summary>
/// <param name="ByTitle">Entries whose window was recognized by its title too.</param>
/// <param name="ByAppOnly">Entries whose window was recognized only by its app.</param>
/// <param name="NotSeen">Entries no window was matched to: still waiting, or expired.</param>
public sealed record RestoreSummary(int ByTitle, int ByAppOnly, IReadOnlyList<RestoreEntry> NotSeen)
{
    /// <summary>Gets the number of entries matched to a window.</summary>
    public int Restored => ByTitle + ByAppOnly;

    /// <summary>Gets the number of saved windows that could be recognized at all (those with a fingerprint).</summary>
    public int Total => Restored + NotSeen.Count;

    /// <summary>Writes the log line of a restore.</summary>
    /// <param name="waitingForMonitor">How many of them are hidden because their monitor isn't connected.</param>
    /// <returns>"Restored 3 of 4 windows (2 by title, 1 by app only); not seen: Budget - Excel."</returns>
    public string Describe(int waitingForMonitor)
    {
        string line = $"Restored {Restored} of {Total} windows ({ByTitle} by title, {ByAppOnly} by app only)";
        if (NotSeen.Count > 0)
        {
            line += "; not seen: " + string.Join(" | ", NotSeen.Select(e =>
                !string.IsNullOrEmpty(e.Fingerprint.Title) ? e.Fingerprint.Title : RestoreIdentity.AppId(e.Fingerprint) ?? "?"));
        }

        return line + (waitingForMonitor > 0 ? $"; {waitingForMonitor} hidden until their monitor is connected" : string.Empty) + ".";
    }
}

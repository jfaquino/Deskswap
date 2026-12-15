using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RemoteDesktop;

namespace Deskswap.Platform;

/// <summary>
/// Reads and keeps what each managed window can be recognized by after a reboot (design §5.3): its app, executable,
/// normalized class and title. A window is read when it joins the pool, its title again when it changes, and a Store
/// frame's app until its hosted app is known. Reading happens in <see cref="Refresh"/>, which the app calls when it
/// saves the layout, never in a switch. Not thread-safe: use from the UI thread.
/// </summary>
/// <param name="appIds">The taskbar's app ids, shared with the taskbar order so each window is read once.</param>
public sealed class WindowFingerprints(AppIds appIds)
{
    private readonly AppIds _appIds = appIds ?? throw new ArgumentNullException(nameof(appIds));
    private readonly Dictionary<WindowId, WindowFingerprint> _known = [];
    private readonly Dictionary<(int ProcessId, long StartTicks), string?> _exePaths = [];
    private readonly HashSet<long> _renamed = [];

    /// <summary>Gets the number of window reads the last <see cref="Refresh"/> did, for the log.</summary>
    public int LastReads { get; private set; }

    /// <summary>Notes that a window's title changed. Cheap: call it from the window event as it comes.</summary>
    /// <param name="window">The window handle.</param>
    public void NoteRenamed(nint window) => _renamed.Add(window);

    /// <summary>
    /// Reads the windows that joined since the last call, the titles that changed and the Store frames whose app wasn't
    /// known yet, and forgets the windows that left.
    /// </summary>
    /// <param name="windows">Every window the pool manages, pinned ones included.</param>
    public void Refresh(IReadOnlyCollection<WindowId> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        int reads = 0;
        var current = windows as IReadOnlySet<WindowId> ?? windows.ToHashSet();
        foreach (var gone in _known.Keys.Where(w => !current.Contains(w)).ToList())
        {
            _known.Remove(gone);
        }

        foreach (var window in windows)
        {
            if (!_known.TryGetValue(window, out var known))
            {
                _known[window] = Read(window);
                reads++;
                continue;
            }

            var updated = known;
            if (_renamed.Contains(window.Handle))
            {
                updated = updated with { Title = TitleOf((nint)window.Handle) };
            }

            if (!_appIds.IsSettled(window))
            {
                updated = updated with { AppId = _appIds.Settle(window) };
            }

            if (!ReferenceEquals(updated, known))
            {
                _known[window] = updated;
                reads++;
            }
        }

        _renamed.Clear();
        var processes = windows.Select(w => (w.ProcessId, w.ProcessStartTicks)).ToHashSet();
        foreach (var gone in _exePaths.Keys.Where(p => !processes.Contains(p)).ToList())
        {
            _exePaths.Remove(gone);
        }

        LastReads = reads;
    }

    /// <summary>Gets a window's fingerprint as last read, without its monitor and placement (the caller knows them).</summary>
    /// <param name="window">The window.</param>
    /// <returns>The fingerprint, or <see langword="null"/> if the window hasn't been read.</returns>
    public WindowFingerprint? Get(WindowId window) => _known.GetValueOrDefault(window);

    /// <summary>
    /// Reads when this Windows session started and the user signed in to it (m4-plan §2.1.2). The sign-in time is the
    /// session's, not the process's token's, so restarting Deskswap as administrator stays in the same session.
    /// </summary>
    /// <returns>The stamp; its sign-in time is <see langword="null"/> if Windows didn't say.</returns>
    public static SessionStamp ReadSession()
    {
        var now = DateTimeOffset.UtcNow;
        var boot = now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        boot = new DateTimeOffset(boot.Ticks - (boot.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        return new SessionStamp(boot, ReadSignInTime());
    }

    private static unsafe DateTimeOffset? ReadSignInTime()
    {
        if (!PInvoke.ProcessIdToSessionId((uint)Environment.ProcessId, out uint session)
            || !PInvoke.WTSQuerySessionInformation(HANDLE.Null, session, WTS_INFO_CLASS.WTSSessionInfo, out PWSTR buffer, out uint bytes))
        {
            return null;
        }

        try
        {
            if (bytes < sizeof(WTSINFOW))
            {
                return null;
            }

            long logon = ((WTSINFOW*)buffer.Value)->LogonTime;
            return logon > 0 ? DateTimeOffset.FromFileTime(logon).ToUniversalTime() : null;
        }
        finally
        {
            PInvoke.WTSFreeMemory(buffer.Value);
        }
    }

    private WindowFingerprint Read(WindowId window)
    {
        nint handle = (nint)window.Handle;
        var process = (window.ProcessId, window.ProcessStartTicks);
        if (!_exePaths.TryGetValue(process, out string? exePath))
        {
            exePath = _exePaths[process] = ProcessInfo.TryGetImagePath((uint)window.ProcessId);
        }

        string windowClass = WindowInspector.GetClassName(handle);
        return new WindowFingerprint(
            _appIds.Of(window),
            exePath,
            windowClass.Length > 0 ? WindowClasses.Normalize(windowClass) : null,
            TitleOf(handle));
    }

    private static string? TitleOf(nint window) => WindowInspector.GetTitle(window) is { Length: > 0 } title ? title : null;
}

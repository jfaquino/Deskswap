using System.Diagnostics;
using System.Globalization;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Saving the layout (design §5.3, §10, m4-plan §2.7): the pool with each window's fingerprint, written when the pool
/// changes, at most once a minute when only titles or placements changed, and at once on exit and session end.
/// </summary>
internal sealed partial class DeskswapController
{
    /// <summary>A fingerprint refresh this slow is logged: it runs on the UI thread, where a key may be waiting.</summary>
    private const double SlowFingerprintMs = 5;

    private readonly LayoutSaveCadence _saveCadence = new();

    /// <summary>The boot and sign-in this run is in; read once, so every save stamps the same one.</summary>
    private readonly SessionStamp _session = WindowFingerprints.ReadSession();

    private readonly WindowFingerprints _fingerprints;
    private bool _fingerprintsLogged;

    /// <summary>
    /// Saves the layout if it is due (the periodic check, every 2 s): a change to the pool at once, a change only to
    /// titles or placements at most once a minute. The file is written on the writer's thread.
    /// </summary>
    public void SaveLayout()
    {
        if (_sessionEnd.IsSuspended)
        {
            return; // Apps are closing: the layout saved when Windows asked is the one to keep (design §8.5).
        }

        var snapshot = TakeSnapshot();
        var now = DateTime.UtcNow;
        if (_layoutStore.TakeWriteFailed())
        {
            _saveCadence.Forget();
        }

        if (_saveCadence.IsDue(snapshot, now))
        {
            _layoutStore.SaveIfChanged(snapshot);
            _saveCadence.Saved(snapshot, now);
        }
    }

    /// <summary>
    /// Saves the layout now if anything changed, titles included. For exit and pause; does nothing while the session is
    /// ending, when it was saved already (design §8.5). The file is written on the writer's thread.
    /// </summary>
    public void SaveLayoutNow()
    {
        if (!_sessionEnd.IsSuspended)
        {
            WriteLayout();
        }
    }

    private void WriteLayout()
    {
        var snapshot = TakeSnapshot();
        _layoutStore.SaveIfChanged(snapshot);
        _saveCadence.Saved(snapshot, DateTime.UtcNow);
    }

    /// <summary>Notes a title change of a managed window, read at the next save (m4-plan §2.7). Cheap: called per event.</summary>
    /// <param name="window">The window handle.</param>
    private void NoteRenamed(nint window) => _fingerprints.NoteRenamed(window);

    /// <summary>The pool, with each window's fingerprint read where needed and where it was last seen on screen.</summary>
    private PoolSnapshot TakeSnapshot()
    {
        var snapshot = _pool.ToSnapshot();
        HashSet<WindowId> managed = [.. snapshot.Windows.Select(w => w.Window), .. (snapshot.Pinned ?? []).Select(p => p.Window)];
        long started = Stopwatch.GetTimestamp();
        _fingerprints.Refresh(managed);
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (_fingerprints.LastReads > 0 && (!_fingerprintsLogged || ms >= SlowFingerprintMs))
        {
            _fingerprintsLogged = true;
            Log.Info(string.Create(CultureInfo.InvariantCulture, $"Layout: read {_fingerprints.LastReads} window fingerprints in {ms:0.0} ms ({managed.Count} windows managed)."));
        }

        snapshot = snapshot.WithIdentity(FingerprintOf, _session);
        return _restore?.KeepUnused(snapshot) ?? snapshot;
    }

    private WindowFingerprint? FingerprintOf(WindowId window) =>
        _fingerprints.Get(window) is not { } fingerprint ? null
        : _applier.LastSeen(window) is { } seen ? fingerprint with { Monitor = seen.Monitor, Placement = seen.Placement }
        : fingerprint;
}

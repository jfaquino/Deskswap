using System.Globalization;
using System.Text.Json;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Saves and loads the desktop layout (design §5.3, §10): atomic writes, no write when nothing changed, and a
/// corrupt file is kept as a backup rather than overwritten. Saves are written by <paramref name="writer"/>'s thread,
/// never on the caller's (smoke-test P10). The file's text is <see cref="LayoutFormat"/>'s; when to save is
/// <see cref="LayoutSaveCadence"/>'s.
/// </summary>
/// <param name="path">The layout file.</param>
/// <param name="writer">Writes the file.</param>
internal sealed class LayoutStore(string path, BackgroundFileWriter writer)
{
    private string? _lastWritten;
    private int _writeFailed;

    /// <summary>Gets the backup path if the file was corrupt when loaded, otherwise <see langword="null"/>.</summary>
    public string? QuarantinedPath { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a write failed since the last save was asked for, so the next periodic check
    /// should save again even if nothing changed since. Clears it.
    /// </summary>
    /// <returns><see langword="true"/> if a write failed.</returns>
    public bool TakeWriteFailed() => Interlocked.Exchange(ref _writeFailed, 0) != 0;

    /// <summary>Loads the saved layout.</summary>
    /// <returns>The snapshot, or <see langword="null"/> if there is none or it was unreadable.</returns>
    public PoolSnapshot? Load()
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(path);
            var snapshot = LayoutFormat.Read(json);
            _lastWritten = json;
            return snapshot;
        }
        catch (JsonException)
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            QuarantinedPath = $"{path}.corrupt-{stamp}";
            File.Move(path, QuarantinedPath, overwrite: true);
            return null;
        }
    }

    /// <summary>
    /// Saves the layout unless it is identical to the last one saved. Returns at once: the file is written on the
    /// writer's thread, and a failed write is logged and tried again at the next save.
    /// </summary>
    /// <param name="snapshot">The layout to save.</param>
    public void SaveIfChanged(PoolSnapshot snapshot)
    {
        string json = LayoutFormat.Write(snapshot);
        if (json == Volatile.Read(ref _lastWritten))
        {
            return;
        }

        Volatile.Write(ref _lastWritten, json);
        writer.Replace(path, json, ex =>
        {
            Interlocked.CompareExchange(ref _lastWritten, null, json); // Not on disk after all: the next save writes it.
            Volatile.Write(ref _writeFailed, 1);
            Log.Error("Could not save the layout.", ex);
        });
    }
}

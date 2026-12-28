using System.Text.Json.Nodes;
using Deskswap.App.Resources;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Loads and saves <c>settings.json</c> (design §10, m4-plan §2.3). Values that can't be read fall back to their
/// defaults one at a time; keys this version doesn't know are kept; every save keeps the previous copy as
/// <c>settings.json.bak</c>; a corrupt file is quarantined and the backup, else the defaults, used with a tray notice.
/// Lives on the UI thread; files are written by <see cref="AppFiles.Writer"/>'s thread.
/// </summary>
internal sealed class SettingsStore
{
    private readonly BackedUpFile _file;
    private SettingsRead _basis = SettingsJson.Read(null);
    private string? _lastWritten;
    private bool _saveBlocked;

    /// <summary>Initializes a new instance of the <see cref="SettingsStore"/> class. Call <see cref="Load"/> next.</summary>
    /// <param name="path">The settings file.</param>
    /// <param name="writer">Writes it.</param>
    public SettingsStore(string path, BackgroundFileWriter writer) => _file = new BackedUpFile(path, writer);

    /// <summary>Raised on the UI thread after <see cref="Update"/> changed the settings.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets the current settings.</summary>
    public DeskswapSettings Current => _basis.Settings;

    /// <summary>Gets what the tray should tell the user after <see cref="Load"/>, or <see langword="null"/> for nothing.</summary>
    public string? Notice { get; private set; }

    /// <summary>
    /// Reads the settings, once at startup, before the hooks start: this is a file call on the caller's thread (m4-plan
    /// §2.3). Writes the file back if it was missing, recovered, or lacked keys this version adds (a new command's keys).
    /// </summary>
    public void Load()
    {
        var load = _file.Load(text => SettingsJson.TryParse(text, out _));
        foreach (string quarantined in load.Quarantined)
        {
            Log.Info($"Settings file was corrupt and was moved to {quarantined}.");
        }

        switch (load.Source)
        {
            case BackedUpFileSource.Backup:
                Log.Info($"Settings were loaded from the last good copy, {_file.BackupPath}.");
                Notice = Strings.NotifySettingsFromBackup;
                break;
            case BackedUpFileSource.Defaults:
                Log.Info("Settings were reset to the defaults: no good copy was left.");
                Notice = Strings.NotifySettingsReset;
                break;
            case BackedUpFileSource.Unreadable:
                Log.Error("Could not read the settings; using the defaults, and not saving them, until the next start.", load.Error!);
                Notice = Strings.NotifySettingsUnreadable;
                _saveBlocked = true;
                break;
        }

        JsonObject? document = load.Text is not null && SettingsJson.TryParse(load.Text, out var parsed) ? parsed : null;
        _basis = SettingsJson.Read(document);
        foreach (string problem in _basis.Problems)
        {
            Log.Info($"Settings: {problem}");
        }

        if (_basis.PauseShortcutAdded is { } chord)
        {
            Notice ??= Strings.NotifyPauseShortcut(ShortcutKeys.CreateText().Write(chord));
        }

        if (load.Source == BackedUpFileSource.File)
        {
            _lastWritten = SettingsJson.Serialize(_basis.Document);
        }

        if (!_saveBlocked)
        {
            var completed = SettingsJson.Write(_basis.Settings, _basis);
            _basis = _basis with { Document = completed };
            Save(completed);
        }
    }

    /// <summary>Changes the settings: saves them and raises <see cref="Changed"/>. Nothing happens if they are the same.</summary>
    /// <param name="settings">The new settings.</param>
    public void Update(DeskswapSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings == Current)
        {
            return;
        }

        var document = SettingsJson.Write(settings, _basis);
        _basis = new SettingsRead(settings, document, [], []);
        Save(document);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Saves a document unless it is what was last read or written. Returns at once; a failed write is logged and tried
    /// again at the next save.
    /// </summary>
    private void Save(JsonObject document)
    {
        string json = SettingsJson.Serialize(document);
        if (json == Volatile.Read(ref _lastWritten))
        {
            return;
        }

        if (_saveBlocked)
        {
            Log.Info("Settings were not saved: the file couldn't be read at startup, and saving could overwrite it.");
            return;
        }

        Volatile.Write(ref _lastWritten, json);
        _file.Save(json, ex =>
        {
            Interlocked.CompareExchange(ref _lastWritten, null, json); // Not on disk after all: the next save writes it.
            Log.Error("Could not save the settings.", ex);
        });
    }
}

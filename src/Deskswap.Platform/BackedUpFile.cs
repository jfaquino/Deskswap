using System.Globalization;

namespace Deskswap.Platform;

/// <summary>Where the content <see cref="BackedUpFile.Load"/> returned came from.</summary>
public enum BackedUpFileSource
{
    /// <summary>There is no file yet (first run, or the user deleted it): use the defaults, without a notice.</summary>
    Missing,

    /// <summary>The file itself.</summary>
    File,

    /// <summary>The file was corrupt and was quarantined; the last good copy (<c>.bak</c>) was used.</summary>
    Backup,

    /// <summary>The file was corrupt and was quarantined, and there was no good backup: use the defaults.</summary>
    Defaults,

    /// <summary>
    /// The file couldn't be read or quarantined (locked, no access): use the defaults, and don't save over it.
    /// </summary>
    Unreadable,
}

/// <summary>What <see cref="BackedUpFile.Load"/> found.</summary>
/// <param name="Text">The content to use, or <see langword="null"/> for the defaults.</param>
/// <param name="Source">Where <paramref name="Text"/> came from.</param>
/// <param name="Quarantined">The corrupt files moved aside, as <c>*.corrupt-&lt;timestamp&gt;</c>.</param>
/// <param name="Error">Why the file couldn't be read, for <see cref="BackedUpFileSource.Unreadable"/>.</param>
public sealed record BackedUpFileLoad(string? Text, BackedUpFileSource Source, IReadOnlyList<string> Quarantined, Exception? Error = null);

/// <summary>
/// A user file with a last good copy (design §10): <c>settings.json</c> now, and later <c>rules.json</c>. Every save
/// replaces the file atomically and keeps the content it replaced as <c>&lt;file&gt;.bak</c>. A corrupt file is never
/// overwritten: it is moved to <c>&lt;file&gt;.corrupt-&lt;timestamp&gt;</c>, and the backup is used if it is good.
/// </summary>
/// <remarks>
/// <see cref="Load"/> reads on the caller's thread: it is meant for startup, once, before the hooks start (m4-plan
/// §2.3). <see cref="Save"/> returns at once; the file is written by <paramref name="writer"/>'s thread.
/// </remarks>
/// <param name="path">The file.</param>
/// <param name="writer">Writes the file and its backup.</param>
public sealed class BackedUpFile(string path, BackgroundFileWriter writer)
{
    /// <summary>Gets the file's path.</summary>
    public string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));

    /// <summary>Gets the last good copy's path, <c>&lt;file&gt;.bak</c>.</summary>
    public string BackupPath => Path + ".bak";

    /// <summary>
    /// Reads the file, falling back to its backup and then to nothing. A good file also becomes the backup, if the
    /// backup differs, so the copy used after a corruption is the one last loaded.
    /// </summary>
    /// <param name="isValid">Whether a text is usable; anything else is corrupt.</param>
    /// <returns>The text to use and where it came from.</returns>
    public BackedUpFileLoad Load(Func<string, bool> isValid)
    {
        ArgumentNullException.ThrowIfNull(isValid);
        var quarantined = new List<string>();
        try
        {
            string? text = ReadIfExists(Path);
            if (text is null)
            {
                return new BackedUpFileLoad(null, BackedUpFileSource.Missing, quarantined);
            }

            if (isValid(text))
            {
                KeepAsBackup(text);
                return new BackedUpFileLoad(text, BackedUpFileSource.File, quarantined);
            }

            quarantined.Add(Quarantine(Path));
            string? backup = ReadIfExists(BackupPath);
            if (backup is not null && isValid(backup))
            {
                return new BackedUpFileLoad(backup, BackedUpFileSource.Backup, quarantined);
            }

            if (backup is not null)
            {
                quarantined.Add(Quarantine(BackupPath));
            }

            return new BackedUpFileLoad(null, BackedUpFileSource.Defaults, quarantined);
        }
        catch (IOException ex)
        {
            return new BackedUpFileLoad(null, BackedUpFileSource.Unreadable, quarantined, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new BackedUpFileLoad(null, BackedUpFileSource.Unreadable, quarantined, ex);
        }
    }

    /// <summary>
    /// Saves new content. Returns at once: the file is written on the writer's thread, through a temp file, and the
    /// content it replaces becomes the backup.
    /// </summary>
    /// <param name="content">The new content.</param>
    /// <param name="failed">Called on the writer's thread if the write fails.</param>
    public void Save(string content, Action<Exception>? failed = null) =>
        writer.ReplaceWithBackup(Path, content, BackupPath, failed);

    private static string? ReadIfExists(string file) => File.Exists(file) ? File.ReadAllText(file) : null;

    private static string Quarantine(string file)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string target = $"{file}.corrupt-{stamp}";
        File.Move(file, target, overwrite: true);
        return target;
    }

    private void KeepAsBackup(string text)
    {
        string? backup;
        try
        {
            backup = ReadIfExists(BackupPath);
        }
        catch (IOException)
        {
            backup = null; // Rewritten below; if it can't be, the next save tries again.
        }
        catch (UnauthorizedAccessException)
        {
            backup = null;
        }

        if (backup != text)
        {
            writer.Replace(BackupPath, text);
        }
    }
}

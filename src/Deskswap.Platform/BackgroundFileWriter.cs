namespace Deskswap.Platform;

/// <summary>
/// Writes files on a thread of its own, so that no file call runs on the thread that asks for it (design §12,
/// smoke-test P10). While another app writes a lot, Windows' file cache holds up file writes for hundreds of ms, even
/// appending one line; on the UI thread that delayed the next switch.
/// </summary>
/// <remarks>
/// Appends to a file are written in the order asked for, the ones waiting together in one write. A replacement keeps
/// only the newest content asked for a path and goes through a temp file and a rename, so a reader never sees half of
/// it. What is still queued when the process dies is lost: <see cref="Flush"/> before exiting. Appends waiting beyond
/// a limit are left out, and a note says how many, so a disk held up for long doesn't fill memory.
/// </remarks>
public sealed class BackgroundFileWriter : IDisposable
{
    /// <summary>How many characters of appends may wait before more are left out: about 2 MB.</summary>
    public const int DefaultMaxPendingChars = 1 << 20;

    private readonly object _gate = new(); // Not a Lock: Monitor.Wait and Pulse need an object.
    private readonly Queue<Operation> _queue = new();
    private readonly Dictionary<string, Replacement> _replacements = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>For each file, the appends left out since its last note was queued.</summary>
    private readonly Dictionary<string, DropCount> _dropped = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxPendingChars;
    private readonly Thread _thread;
    private int _pendingChars;
    private bool _stopping;

    /// <summary>Initializes a new instance of the <see cref="BackgroundFileWriter"/> class and starts its thread.</summary>
    /// <param name="name">The thread's name, for diagnostics.</param>
    public BackgroundFileWriter(string name)
        : this(name, DefaultMaxPendingChars)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="BackgroundFileWriter"/> class with a given backlog limit.</summary>
    /// <param name="name">The thread's name.</param>
    /// <param name="maxPendingChars">How many characters of appends may wait before more are left out.</param>
    internal BackgroundFileWriter(string name, int maxPendingChars)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPendingChars);
        _maxPendingChars = maxPendingChars;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.Start();
    }

    /// <summary>
    /// Appends text to a file, after the appends asked for before it. If the file is already longer than
    /// <paramref name="rotateAtBytes"/>, it is first renamed to <c>&lt;path&gt;.old</c>, replacing that one.
    /// Failures are ignored: an append is for a log, which must never break the app.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="text">The text.</param>
    /// <param name="rotateAtBytes">The length past which the file starts over.</param>
    /// <returns><see langword="false"/> if the backlog is full and the text was left out.</returns>
    public bool Append(string path, string text, long rotateAtBytes = long.MaxValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_pendingChars + text.Length > _maxPendingChars)
            {
                if (!_dropped.TryGetValue(path, out var drops))
                {
                    // A note goes where the first one left out would have gone.
                    drops = new DropCount();
                    _dropped[path] = drops;
                    Enqueue(new Operation(OperationKind.Append, path, null, rotateAtBytes, null) { Drops = drops });
                }

                drops.Count++;
                return false;
            }

            _pendingChars += text.Length;
            Enqueue(new Operation(OperationKind.Append, path, text, rotateAtBytes, null));
            return true;
        }
    }

    /// <summary>
    /// Replaces a file's content: written to a temp file, which is then renamed over it. If a replacement of the
    /// same path is still waiting, only the newer content is written.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="content">Its new content.</param>
    /// <param name="failed">Called on the writer's thread if the write fails.</param>
    public void Replace(string path, string content, Action<Exception>? failed = null) =>
        EnqueueReplacement(path, new Replacement(content, failed, null));

    /// <summary>
    /// Replaces a file's content as <see cref="Replace"/> does, and keeps the content it replaces as
    /// <paramref name="backupPath"/> (with <see cref="File.Replace(string, string, string?, bool)"/>), as the last good
    /// copy of a settings file (design §10). If the file doesn't exist yet, the backup is left as it is.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="content">Its new content.</param>
    /// <param name="backupPath">Where the replaced content goes, replacing what is there.</param>
    /// <param name="failed">Called on the writer's thread if the write fails.</param>
    public void ReplaceWithBackup(string path, string content, string backupPath, Action<Exception>? failed = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        EnqueueReplacement(path, new Replacement(content, failed, backupPath));
    }

    /// <summary>Waits until everything asked for before this call is written (or has failed).</summary>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns><see langword="true"/> if it was all written in time.</returns>
    public bool Flush(TimeSpan timeout)
    {
        using var done = new ManualResetEventSlim();
        lock (_gate)
        {
            if (_stopping)
            {
                return !_thread.IsAlive;
            }

            Enqueue(new Operation(OperationKind.Barrier, string.Empty, null, 0, done));
        }

        return done.Wait(timeout);
    }

    /// <summary>Writes what is queued (waiting up to 5 s for it) and stops the thread.</summary>
    public void Dispose()
    {
        if (!Flush(TimeSpan.FromSeconds(5)))
        {
            return; // Held up: the thread is a background thread, so it ends with the process.
        }

        lock (_gate)
        {
            _stopping = true;
            Monitor.PulseAll(_gate);
        }

        _thread.Join(TimeSpan.FromSeconds(1));
    }

    /// <summary>Runs an action on the writer's thread, in turn with the writes. For tests.</summary>
    /// <param name="action">The action.</param>
    internal void Post(Action action)
    {
        lock (_gate)
        {
            Enqueue(new Operation(OperationKind.Action, string.Empty, null, 0, null) { Action = action });
        }
    }

    private void EnqueueReplacement(string path, Replacement replacement)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(replacement.Content, "content");
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            bool waiting = _replacements.ContainsKey(path);
            _replacements[path] = replacement;
            if (!waiting)
            {
                Enqueue(new Operation(OperationKind.Replace, path, null, 0, null));
            }
        }
    }

    private void Enqueue(Operation operation)
    {
        _queue.Enqueue(operation);
        Monitor.Pulse(_gate);
    }

    private void Run()
    {
        var batch = new List<Operation>();
        while (true)
        {
            lock (_gate)
            {
                while (_queue.Count == 0 && !_stopping)
                {
                    Monitor.Wait(_gate);
                }

                if (_queue.Count == 0)
                {
                    return;
                }

                batch.AddRange(_queue);
                _queue.Clear();
            }

            Write(batch);
            batch.Clear();
        }
    }

    private void Write(List<Operation> batch)
    {
        for (int i = 0; i < batch.Count; i++)
        {
            var operation = batch[i];
            switch (operation.Kind)
            {
                case OperationKind.Append:
                    // The appends to the same file that follow go in the same write.
                    int end = i + 1;
                    while (end < batch.Count && batch[end].Kind == OperationKind.Append
                        && string.Equals(batch[end].Path, operation.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        end++;
                    }

                    WriteAppends(batch, i, end);
                    i = end - 1;
                    break;
                case OperationKind.Replace:
                    WriteReplacement(operation.Path);
                    break;
                case OperationKind.Barrier:
                    operation.Done!.Set();
                    break;
                case OperationKind.Action:
                    operation.Action!();
                    break;
            }
        }
    }

    private void WriteAppends(List<Operation> batch, int start, int end)
    {
        string path = batch[start].Path;
        var text = new System.Text.StringBuilder();
        int chars = 0;
        for (int i = start; i < end; i++)
        {
            if (batch[i].Drops is { } drops)
            {
                int count;
                lock (_gate)
                {
                    count = drops.Count;
                    _dropped.Remove(path); // Appends left out from now on get a note of their own.
                }

                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"[{count} more lines were left out: writing this file was held up]{Environment.NewLine}");
            }
            else
            {
                text.Append(batch[i].Text);
                chars += batch[i].Text!.Length;
            }
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var file = new FileInfo(path);
            if (file.Exists && file.Length > batch[start].RotateAtBytes)
            {
                File.Move(path, path + ".old", overwrite: true);
            }

            File.AppendAllText(path, text.ToString());
        }
        catch (IOException)
        {
            // An append is for a log, which must never break the app: these lines are lost.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
        finally
        {
            lock (_gate)
            {
                _pendingChars -= chars;
            }
        }
    }

    private void WriteReplacement(string path)
    {
        Replacement replacement;
        lock (_gate)
        {
            replacement = _replacements[path];
            _replacements.Remove(path);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, replacement.Content);
            if (replacement.BackupPath is { } backup && File.Exists(path))
            {
                File.Replace(temp, path, backup, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, path, overwrite: true);
            }
        }
        catch (IOException ex)
        {
            replacement.Failed?.Invoke(ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            replacement.Failed?.Invoke(ex);
        }
    }

    private enum OperationKind
    {
        Append,
        Replace,
        Barrier,
        Action,
    }

    private sealed record Operation(OperationKind Kind, string Path, string? Text, long RotateAtBytes, ManualResetEventSlim? Done)
    {
        public Action? Action { get; init; }

        /// <summary>Gets, for the note about appends left out, how many were.</summary>
        public DropCount? Drops { get; init; }
    }

    /// <summary>How many appends to a file were left out since its note was queued.</summary>
    private sealed class DropCount
    {
        public int Count { get; set; }
    }

    private sealed record Replacement(string Content, Action<Exception>? Failed, string? BackupPath);
}

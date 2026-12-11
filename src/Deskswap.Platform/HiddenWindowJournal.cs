using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Deskswap.Platform;

/// <summary>A window recorded in the journal before Deskswap hid it.</summary>
/// <param name="Handle">The window handle.</param>
/// <param name="ProcessId">The owning process id.</param>
/// <param name="ProcessStartTicks">The owning process's UTC start time, in ticks.</param>
/// <param name="Title">The window title when it was hidden, for diagnostics.</param>
public sealed record JournalEntry(long Handle, int ProcessId, long ProcessStartTicks, string? Title)
{
    /// <summary>Gets the window identity.</summary>
    [JsonIgnore]
    public WindowId Window => new(Handle, ProcessId, ProcessStartTicks);

    /// <summary>Creates an entry for a window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="title">Its title.</param>
    /// <returns>The entry.</returns>
    public static JournalEntry For(WindowId window, string? title) => new(window.Handle, window.ProcessId, window.ProcessStartTicks, title);
}

/// <summary>
/// Write-ahead journal of windows Deskswap hid (design §8). A window is recorded in the file <em>before</em> it is hidden
/// and forgotten after it is shown again, so that if Deskswap dies the watchdog or the next start can show every
/// window again.
/// </summary>
/// <remarks>
/// <para>
/// The file only has to outlive Deskswap's process, not Windows: after a crash of Windows or a restart, the hidden
/// windows are gone too. So it is kept open for the instance's whole life and written through a view of it mapped into
/// memory: a write is a copy into pages Windows shares with every other process that opens the file, with no call into
/// the file system, so neither the file cache's throttling of writers while another app writes a lot (smoke-test P9)
/// nor a file-system filter can hold it up. The pages belong to the file, not to the process: if Deskswap is killed
/// right after a write, the next reader still sees it, and Windows writes the pages to the disk in its own time.
/// </para>
/// <para>
/// Layout (little-endian): a 4096-byte header (magic, format version, slot size), then two slots A and B of the same
/// size. Each slot holds a sequence number, the payload's length and CRC-32C, and the payload: the entries as JSON. A
/// write fills the slot not in use and stores its new sequence number last, so a write cut short leaves the other slot
/// as it was; a reader takes the valid slot with the higher sequence number (<see cref="Parse"/>). The slots start at
/// 32 KB, about 100 windows with long titles, and double, outside a switch, once one is half full.
/// </para>
/// </remarks>
public sealed unsafe class HiddenWindowJournal : IDisposable
{
    /// <summary>The current file format version.</summary>
    public const int SchemaVersion = 2;

    /// <summary>"DSWJ" read as a little-endian integer.</summary>
    internal const uint Magic = 0x4A575344;

    /// <summary>The header's size: one page, so the slots start on a page.</summary>
    internal const int HeaderBytes = 4096;

    /// <summary>Each slot's own header: sequence number (8 bytes), payload length (4) and checksum (4).</summary>
    internal const int SlotHeaderBytes = 16;

    /// <summary>A slot's size, header included, in a new file.</summary>
    internal const int InitialSlotBytes = 32 * 1024;

    /// <summary>The largest slot size a reader accepts: far more than any number of windows needs.</summary>
    internal const int MaxSlotBytes = 64 << 20;

    private readonly string _path;
    private readonly Dictionary<WindowId, JournalEntry> _entries = [];
    private FileStream? _file;
    private MemoryMappedFile? _map;
    private MemoryMappedViewAccessor? _view;
    private byte* _base;

    /// <summary>The size of each slot, header included.</summary>
    private int _slotBytes;

    /// <summary>The slot holding the latest write, or -1 if the file has none yet.</summary>
    private int _active = -1;

    /// <summary>The latest write's sequence number.</summary>
    private long _sequence;

    /// <summary>Whether the file is behind the entries (windows forgotten without saving).</summary>
    private bool _unsaved;

    /// <summary>Whether the latest write filled more than half a slot, so the slots should grow outside a switch.</summary>
    private bool _growPending;

    /// <summary>
    /// Initializes a new instance of the <see cref="HiddenWindowJournal"/> class: opens (or creates) the file, loads
    /// any entries left in it, and keeps it mapped until <see cref="Dispose"/>. A journal of the earlier format (JSON,
    /// <see cref="LegacyPathFor"/>) is read once into the new file and then deleted.
    /// </summary>
    /// <param name="path">The journal file path.</param>
    public HiddenWindowJournal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string? legacy = LoadLegacy();
        Open();
        if (legacy is not null)
        {
            Write(); // Before the old file goes, so the windows are always in one of them.
            File.Delete(legacy);
        }
    }

    /// <summary>Gets the default journal path, <c>%LOCALAPPDATA%\Deskswap\journal.dat</c>.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.DataFolderName, "journal.dat");

    /// <summary>Gets the recorded windows.</summary>
    public IReadOnlyCollection<JournalEntry> Entries => _entries.Values;

    /// <summary>Gets the recorded window identities.</summary>
    public IEnumerable<WindowId> Windows => _entries.Keys;

    /// <summary>Gets the path of the quarantined copy if the file was corrupt when loaded, otherwise <see langword="null"/>.</summary>
    public string? QuarantinedPath { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the mapped pages are locked in memory, so a write never waits for Windows to read
    /// one back from the disk.
    /// </summary>
    public bool PagesLocked { get; private set; }

    /// <summary>Gets the path of the earlier JSON journal for a journal path: the same name with <c>.json</c>.</summary>
    /// <param name="path">The journal path.</param>
    /// <returns>The earlier journal's path.</returns>
    public static string LegacyPathFor(string path) => Path.ChangeExtension(Path.GetFullPath(path), ".json");

    /// <summary>Records windows and writes the journal. Call before hiding them.</summary>
    /// <param name="entries">The windows about to be hidden.</param>
    public void Record(IEnumerable<JournalEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        bool changed = false;
        foreach (var entry in entries)
        {
            changed |= _entries.TryAdd(entry.Window, entry);
        }

        if (changed)
        {
            Write();
        }
    }

    /// <summary>Forgets windows that are visible again and writes the journal if anything changed.</summary>
    /// <param name="windows">The windows that were shown.</param>
    /// <param name="save">
    /// Whether to write the file now; otherwise <see cref="Save"/> or the next <see cref="Record"/> does. Until then
    /// the file lists windows that are visible again, which recovery leaves alone.
    /// </param>
    public void Forget(IEnumerable<WindowId> windows, bool save = true)
    {
        ArgumentNullException.ThrowIfNull(windows);
        foreach (var window in windows)
        {
            _unsaved |= _entries.Remove(window);
        }

        if (save)
        {
            Save();
        }
    }

    /// <summary>
    /// Writes the journal if <see cref="Forget"/> changed it without saving, and grows the file if a write filled more
    /// than half a slot. Call after a switch, not during one.
    /// </summary>
    public void Save()
    {
        if (_unsaved)
        {
            Write();
        }

        if (_growPending)
        {
            Grow(_slotBytes * 2);
        }
    }

    /// <summary>Forgets every window and writes the empty journal. The file stays, open, for the next windows.</summary>
    public void Clear()
    {
        _entries.Clear();
        Write();
    }

    /// <summary>Unmaps and closes the file. What was written stays in it.</summary>
    public void Dispose()
    {
        Unmap();
        _file?.Dispose();
        _file = null;
    }

    /// <summary>Reads a journal file's bytes: the entries of its latest valid slot.</summary>
    /// <param name="file">The whole file.</param>
    /// <returns>What the file holds.</returns>
    internal static JournalImage Parse(ReadOnlySpan<byte> file)
    {
        // An empty file, or one whose creation was cut short before its header (written last) was there.
        if (file.Length < sizeof(uint) || BinaryPrimitives.ReadUInt32LittleEndian(file) == 0)
        {
            return JournalImage.Empty(InitialSlotBytes);
        }

        if (file.Length < HeaderBytes || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic
            || BinaryPrimitives.ReadInt32LittleEndian(file[4..]) != SchemaVersion)
        {
            return JournalImage.Corrupt;
        }

        int slotBytes = BinaryPrimitives.ReadInt32LittleEndian(file[8..]);
        if (slotBytes is < InitialSlotBytes or > MaxSlotBytes || slotBytes % HeaderBytes != 0)
        {
            return JournalImage.Corrupt;
        }

        int best = -1;
        long bestSequence = 0;
        IReadOnlyList<JournalEntry> bestEntries = [];
        bool anyWritten = false;
        for (int slot = 0; slot < 2; slot++)
        {
            long offset = HeaderBytes + ((long)slot * slotBytes);
            if (offset + slotBytes > file.Length)
            {
                continue; // Past the end: a file that was never extended this far.
            }

            var bytes = file.Slice((int)offset, slotBytes);
            long sequence = BinaryPrimitives.ReadInt64LittleEndian(bytes);
            anyWritten |= sequence != 0;
            if (sequence <= bestSequence || !TryReadSlot(bytes, out var entries))
            {
                continue;
            }

            best = slot;
            bestSequence = sequence;
            bestEntries = entries;
        }

        if (best >= 0)
        {
            return new JournalImage(JournalState.Valid, slotBytes, best, bestSequence, bestEntries);
        }

        // Never written (both sequence numbers 0) is a new journal; written but no slot readable is a corrupt one.
        return anyWritten ? JournalImage.Corrupt : JournalImage.Empty(slotBytes);
    }

    /// <summary>The CRC-32C of a payload (Castagnoli; the processor's own instruction where it has one).</summary>
    /// <param name="data">The payload.</param>
    /// <returns>The checksum.</returns>
    internal static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        while (data.Length >= sizeof(ulong))
        {
            crc = BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(data));
            data = data[sizeof(ulong)..];
        }

        foreach (byte b in data)
        {
            crc = BitOperations.Crc32C(crc, b);
        }

        return ~crc;
    }

    private static bool TryReadSlot(ReadOnlySpan<byte> slot, out IReadOnlyList<JournalEntry> entries)
    {
        entries = [];
        int length = BinaryPrimitives.ReadInt32LittleEndian(slot[8..]);
        if (length < 0 || length > slot.Length - SlotHeaderBytes)
        {
            return false;
        }

        var payload = slot.Slice(SlotHeaderBytes, length);
        if (Checksum(payload) != BinaryPrimitives.ReadUInt32LittleEndian(slot[12..]))
        {
            return false;
        }

        try
        {
            var file = JsonSerializer.Deserialize(payload, PlatformJsonContext.Default.JournalFile);
            if (file is null)
            {
                return false;
            }

            entries = file.Windows ?? [];
            return true;
        }
        catch (JsonException)
        {
            return false; // A matching checksum over bad JSON: treated as torn, like a mismatch.
        }
    }

    /// <summary>Reads the earlier JSON journal, if there is one; returns its path, or null if there was none to carry over.</summary>
    private string? LoadLegacy()
    {
        string legacy = LegacyPathFor(_path);
        if (string.Equals(legacy, _path, StringComparison.OrdinalIgnoreCase) || !File.Exists(legacy))
        {
            return null;
        }

        try
        {
            using (var stream = File.OpenRead(legacy))
            {
                var file = JsonSerializer.Deserialize(stream, PlatformJsonContext.Default.JournalFile);
                foreach (var entry in file?.Windows ?? [])
                {
                    _entries.TryAdd(entry.Window, entry);
                }
            }

            return legacy;
        }
        catch (JsonException)
        {
            QuarantinedPath = Quarantine(legacy);
            return null;
        }
    }

    private void Open()
    {
        _file = OpenFile();
        var image = ReadImage(_file);
        if (image.State == JournalState.Corrupt)
        {
            _file.Dispose();
            QuarantinedPath = Quarantine(_path);
            _file = OpenFile();
            image = JournalImage.Empty(InitialSlotBytes);
        }

        foreach (var entry in image.Entries)
        {
            _entries.TryAdd(entry.Window, entry);
        }

        _active = image.ActiveSlot;
        _sequence = image.Sequence;
        Map(image.SlotBytes);
        if (image.State == JournalState.Empty)
        {
            // A new file: no slot written yet, then the header, magic last, so a creation cut short reads as empty.
            WriteInt64(SlotOffset(0), 0);
            WriteInt64(SlotOffset(1), 0);
            WriteInt32(4, SchemaVersion);
            WriteInt32(8, _slotBytes);
            Volatile.Write(ref *(uint*)_base, Magic);
        }
    }

    private FileStream OpenFile() =>
        new(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);

    private static JournalImage ReadImage(FileStream file)
    {
        if (file.Length > HeaderBytes + (2L * MaxSlotBytes))
        {
            return JournalImage.Corrupt;
        }

        byte[] bytes = new byte[file.Length];
        file.Position = 0;
        file.ReadExactly(bytes);
        return Parse(bytes);
    }

    private static string Quarantine(string path)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string quarantined = $"{path}.corrupt-{stamp}";
        File.Move(path, quarantined, overwrite: true);
        return quarantined;
    }

    /// <summary>Maps the header and two slots of <paramref name="slotBytes"/> (extending the file if needed) and locks them in memory.</summary>
    private void Map(int slotBytes)
    {
        long capacity = HeaderBytes + (2L * slotBytes);
        _map = MemoryMappedFile.CreateFromFile(_file!, mapName: null, capacity, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: true);
        _view = _map.CreateViewAccessor(0, capacity, MemoryMappedFileAccess.ReadWrite);
        byte* pointer = null;
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
        _base = pointer + _view.PointerOffset;
        _slotBytes = slotBytes;
        PagesLocked = Lock(_base, (nuint)capacity);
    }

    private void Unmap()
    {
        if (_view is not null)
        {
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view.Dispose();
            _view = null;
        }

        _map?.Dispose();
        _map = null;
        _base = null;
    }

    /// <summary>
    /// Locks the view's pages in memory. Windows lets a process lock only up to its minimum working set, so if that is
    /// too small it is raised by the view's size once and the lock tried again.
    /// </summary>
    private static bool Lock(byte* address, nuint bytes)
    {
        if (PInvoke.VirtualLock(address, bytes))
        {
            return true;
        }

        if ((WIN32_ERROR)Marshal.GetLastPInvokeError() != WIN32_ERROR.ERROR_WORKING_SET_QUOTA)
        {
            return false;
        }

        using var process = Process.GetCurrentProcess();
        nint extra = (nint)bytes;
        try
        {
            // The maximum first: Windows refuses a minimum above it.
            nint minimum = process.MinWorkingSet + extra;
            process.MaxWorkingSet = Math.Max(process.MaxWorkingSet, minimum) + extra;
            process.MinWorkingSet = minimum;
        }
        catch (Win32Exception)
        {
            return false; // Left unlocked: a write may then wait for a page to be read back, as any unlocked page.
        }

        return PInvoke.VirtualLock(address, bytes);
    }

    /// <summary>Writes the entries to the slot not in use; its sequence number goes last, so a write cut short is never read.</summary>
    private void Write()
    {
        ObjectDisposedException.ThrowIf(_base is null, this);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new JournalFile(SchemaVersion, [.. _entries.Values]), PlatformJsonContext.Default.JournalFile);
        if (payload.Length > _slotBytes - SlotHeaderBytes)
        {
            // Can't wait for the switch to end: the windows must be on file before they are hidden.
            Grow(SlotSizeFor(payload.Length));
        }

        WriteSlot(_active == 0 ? 1 : 0, payload);
        _unsaved = false;
        _growPending = payload.Length > (_slotBytes - SlotHeaderBytes) / 2;
    }

    private void WriteSlot(int slot, ReadOnlySpan<byte> payload)
    {
        long offset = SlotOffset(slot);
        payload.CopyTo(new Span<byte>(_base + offset + SlotHeaderBytes, payload.Length));
        WriteInt32(offset + 8, payload.Length);
        WriteInt32(offset + 12, (int)Checksum(payload));
        Volatile.Write(ref *(long*)(_base + offset), ++_sequence);
        _active = slot;
    }

    /// <summary>
    /// Doubles the slots (or more, to <paramref name="slotBytes"/>) without a moment where no slot is readable: the
    /// file is extended, the latest write copied to slot A (which stays where it is), and only then does the header
    /// give the new size, which moves slot B to the new, zeroed end of the file.
    /// </summary>
    private void Grow(int slotBytes)
    {
        if (slotBytes > MaxSlotBytes)
        {
            throw new InvalidOperationException($"The journal can't hold {_entries.Count} windows.");
        }

        int oldSlotBytes = _slotBytes;
        byte[]? latest = _active == 1 ? ReadPayload(1) : null;
        Unmap();
        Map(Math.Max(slotBytes, oldSlotBytes * 2));
        if (latest is not null)
        {
            WriteSlot(0, latest); // Still laid out the old way here: A is the latest.
        }

        WriteInt64(SlotOffset(1), 0);
        Volatile.Write(ref *(int*)(_base + 8), _slotBytes);
        _active = _sequence == 0 ? -1 : 0;
        _growPending = false;
    }

    private byte[] ReadPayload(int slot)
    {
        long offset = HeaderBytes + ((long)slot * _slotBytes);
        int length = *(int*)(_base + offset + 8);
        return new ReadOnlySpan<byte>(_base + offset + SlotHeaderBytes, length).ToArray();
    }

    private static int SlotSizeFor(int payloadBytes)
    {
        long size = InitialSlotBytes;
        while (size - SlotHeaderBytes < 2L * payloadBytes)
        {
            size *= 2;
        }

        return (int)Math.Min(size, int.MaxValue);
    }

    private long SlotOffset(int slot) => HeaderBytes + ((long)slot * _slotBytes);

    private void WriteInt32(long offset, int value) => *(int*)(_base + offset) = value;

    private void WriteInt64(long offset, long value) => *(long*)(_base + offset) = value;
}

/// <summary>What a journal file holds.</summary>
internal enum JournalState
{
    /// <summary>New or never written: no windows.</summary>
    Empty,

    /// <summary>A readable slot.</summary>
    Valid,

    /// <summary>Not a journal, or no slot readable though one was written.</summary>
    Corrupt,
}

/// <summary>A journal file as read by <see cref="HiddenWindowJournal.Parse"/>.</summary>
/// <param name="State">What the file holds.</param>
/// <param name="SlotBytes">The size of each slot, header included.</param>
/// <param name="ActiveSlot">The slot read (0 or 1), or -1.</param>
/// <param name="Sequence">That slot's sequence number.</param>
/// <param name="Entries">The windows in it.</param>
internal sealed record JournalImage(JournalState State, int SlotBytes, int ActiveSlot, long Sequence, IReadOnlyList<JournalEntry> Entries)
{
    /// <summary>Gets a corrupt file.</summary>
    public static JournalImage Corrupt { get; } = new(JournalState.Corrupt, HiddenWindowJournal.InitialSlotBytes, -1, 0, []);

    /// <summary>A file with no windows yet.</summary>
    /// <param name="slotBytes">Its slot size.</param>
    /// <returns>The image.</returns>
    public static JournalImage Empty(int slotBytes) => new(JournalState.Empty, slotBytes, -1, 0, []);
}

/// <summary>A journal's payload (and, up to format version 1, the whole <c>journal.json</c>).</summary>
/// <param name="SchemaVersion">The format version.</param>
/// <param name="Windows">The hidden windows.</param>
internal sealed record JournalFile(int SchemaVersion, IReadOnlyList<JournalEntry> Windows);

/// <summary>Source-generated JSON metadata for Platform files.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(JournalFile))]
internal sealed partial class PlatformJsonContext : JsonSerializerContext;

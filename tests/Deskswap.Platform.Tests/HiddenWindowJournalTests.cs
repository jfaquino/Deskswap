using System.Buffers.Binary;
using System.Text;
using Deskswap.Core;

namespace Deskswap.Platform.Tests;

/// <summary>Design §8: the write-ahead journal survives restarts and never loses entries silently.</summary>
public sealed class HiddenWindowJournalTests : IDisposable
{
    private const int Slot0 = HiddenWindowJournal.HeaderBytes;
    private const int Slot1 = HiddenWindowJournal.HeaderBytes + HiddenWindowJournal.InitialSlotBytes;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "deskswap-tests", Guid.NewGuid().ToString("N"));

    private string JournalPath => Path.Combine(_directory, "journal.dat");

    private string LegacyPath => Path.Combine(_directory, "journal.json");

    [Fact]
    public void Record_writes_entries_that_a_new_instance_reads_back()
    {
        using var journal = new HiddenWindowJournal(JournalPath);

        journal.Record([Entry(1, "Notepad"), Entry(2, "Chrome")]);

        Assert.Equal(journal.Windows.OrderBy(w => w.Handle), Reload().Windows.OrderBy(w => w.Handle));
        Assert.Contains(Reload().Entries, e => e.Title == "Chrome");
    }

    [Fact]
    public void A_write_is_in_the_file_while_the_writer_still_has_it_open()
    {
        // What a reader sees after the writer is killed: the mapped pages, through an ordinary read of the file.
        using var journal = new HiddenWindowJournal(JournalPath);

        journal.Record([Entry(1), Entry(2)]);

        var image = HiddenWindowJournal.Parse(ReadShared());
        Assert.Equal(JournalState.Valid, image.State);
        Assert.Equal([Window(1), Window(2)], image.Entries.Select(e => e.Window).OrderBy(w => w.Handle));
    }

    [Fact]
    public void Forget_removes_entries_from_disk()
    {
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1), Entry(2)]);

        journal.Forget([Window(1)]);

        Assert.Equal([Window(2)], Reload().Windows);
    }

    [Fact]
    public void Forget_without_saving_leaves_the_file_until_Save()
    {
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1), Entry(2)]);

        journal.Forget([Window(1)], save: false);

        Assert.Equal([Window(2)], journal.Windows);
        Assert.Equal(2, Reload().Entries.Count); // Lists a window too many, never too few.
        journal.Save();
        Assert.Equal([Window(2)], Reload().Windows);
    }

    [Fact]
    public void Record_after_an_unsaved_Forget_writes_both()
    {
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1), Entry(2)]);
        journal.Forget([Window(1)], save: false);

        journal.Record([Entry(3)]);

        Assert.Equal([Window(2), Window(3)], Reload().Windows.OrderBy(w => w.Handle));
    }

    [Fact]
    public void Recording_the_same_window_twice_keeps_one_entry()
    {
        using var journal = new HiddenWindowJournal(JournalPath);

        journal.Record([Entry(1, "first")]);
        journal.Record([Entry(1, "second")]);

        Assert.Equal("first", Assert.Single(Reload().Entries).Title);
    }

    [Fact]
    public void Same_handle_from_another_process_is_a_separate_entry()
    {
        using var journal = new HiddenWindowJournal(JournalPath);

        journal.Record([Entry(1), new JournalEntry(1, ProcessId: 99, ProcessStartTicks: 7, Title: null)]);

        Assert.Equal(2, Reload().Entries.Count);
    }

    [Fact]
    public void Clear_empties_the_file_and_keeps_it()
    {
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1)]);

        journal.Clear();

        Assert.Empty(journal.Entries);
        Assert.True(File.Exists(JournalPath));
        Assert.Empty(Reload().Entries);
        journal.Record([Entry(2)]);
        Assert.Equal([Window(2)], Reload().Windows);
    }

    [Fact]
    public void Writes_alternate_between_the_slots_and_the_newest_wins()
    {
        using (var journal = new HiddenWindowJournal(JournalPath))
        {
            journal.Record([Entry(1)]); // Slot A, sequence 1.
            journal.Record([Entry(2)]); // Slot B, sequence 2.
            journal.Record([Entry(3)]); // Slot A, sequence 3.
        }

        byte[] file = File.ReadAllBytes(JournalPath);
        Assert.Equal(3, BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(Slot0)));
        Assert.Equal(2, BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(Slot1)));
        var image = HiddenWindowJournal.Parse(file);
        Assert.Equal(0, image.ActiveSlot);
        Assert.Equal(3, image.Entries.Count);
    }

    [Fact]
    public void A_write_cut_short_leaves_the_previous_state()
    {
        // Killed while filling slot B: its payload is half new, and its sequence number (stored last) still the old one.
        WriteThree();
        Patch(file =>
        {
            Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"windows\":[{\"han").CopyTo(file, Slot1 + HiddenWindowJournal.SlotHeaderBytes);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(Slot1 + 8), 4000);
        });

        using var journal = new HiddenWindowJournal(JournalPath);

        Assert.Null(journal.QuarantinedPath);
        Assert.Equal([Window(1), Window(2), Window(3)], journal.Windows.OrderBy(w => w.Handle));
    }

    [Fact]
    public void A_newest_slot_whose_checksum_fails_falls_back_to_the_other()
    {
        WriteThree();
        Patch(file => file[Slot0 + HiddenWindowJournal.SlotHeaderBytes + 5] ^= 0x20); // Slot A holds the newest write.

        using var journal = new HiddenWindowJournal(JournalPath);

        Assert.Null(journal.QuarantinedPath);
        Assert.Equal([Window(1), Window(2)], journal.Windows.OrderBy(w => w.Handle));
    }

    [Fact]
    public void A_garbage_slot_with_a_huge_sequence_number_is_ignored()
    {
        WriteThree();
        Patch(file =>
        {
            new Random(7).NextBytes(file.AsSpan(Slot1, HiddenWindowJournal.InitialSlotBytes));
            BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(Slot1), long.MaxValue);
        });

        var image = HiddenWindowJournal.Parse(File.ReadAllBytes(JournalPath));

        Assert.Equal(JournalState.Valid, image.State);
        Assert.Equal(0, image.ActiveSlot);
        Assert.Equal(3, image.Entries.Count);
    }

    [Fact]
    public void A_slot_with_a_length_past_its_end_is_ignored()
    {
        WriteThree();
        Patch(file => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(Slot0 + 8), int.MaxValue));

        Assert.Equal(2, HiddenWindowJournal.Parse(File.ReadAllBytes(JournalPath)).Entries.Count);
    }

    [Fact]
    public void A_matching_checksum_over_bad_json_is_ignored()
    {
        WriteThree();
        Patch(file =>
        {
            byte[] payload = Encoding.UTF8.GetBytes("not json at all");
            payload.CopyTo(file, Slot0 + HiddenWindowJournal.SlotHeaderBytes);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(Slot0 + 8), payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Slot0 + 12), HiddenWindowJournal.Checksum(payload));
        });

        Assert.Equal(2, HiddenWindowJournal.Parse(File.ReadAllBytes(JournalPath)).Entries.Count);
    }

    [Fact]
    public void A_file_whose_slots_are_both_unreadable_is_quarantined_not_deleted()
    {
        WriteThree();
        Patch(file =>
        {
            file[Slot0 + HiddenWindowJournal.SlotHeaderBytes + 5] ^= 0x20;
            file[Slot1 + HiddenWindowJournal.SlotHeaderBytes + 5] ^= 0x20;
        });
        byte[] before = File.ReadAllBytes(JournalPath);

        using var journal = new HiddenWindowJournal(JournalPath);

        Assert.Empty(journal.Entries);
        Assert.NotNull(journal.QuarantinedPath);
        Assert.Equal(before, File.ReadAllBytes(journal.QuarantinedPath));
        journal.Record([Entry(4)]);
        Assert.Equal([Window(4)], Reload().Windows);
    }

    [Fact]
    public void A_file_that_is_not_a_journal_is_quarantined()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(JournalPath, "{ not a journal");

        using var journal = new HiddenWindowJournal(JournalPath);

        Assert.Empty(journal.Entries);
        Assert.NotNull(journal.QuarantinedPath);
        Assert.Equal("{ not a journal", File.ReadAllText(journal.QuarantinedPath));
    }

    [Fact]
    public void A_creation_cut_short_reads_as_empty_not_corrupt()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(JournalPath, new byte[Slot1 + HiddenWindowJournal.InitialSlotBytes]); // Extended, header not yet written.

        using var journal = new HiddenWindowJournal(JournalPath);

        Assert.Empty(journal.Entries);
        Assert.Null(journal.QuarantinedPath);
    }

    [Fact]
    public void A_new_file_never_written_reads_as_empty()
    {
        using (new HiddenWindowJournal(JournalPath))
        {
        }

        var image = HiddenWindowJournal.Parse(File.ReadAllBytes(JournalPath));
        Assert.Equal(JournalState.Empty, image.State);
        Assert.Equal(HiddenWindowJournal.InitialSlotBytes, image.SlotBytes);
    }

    [Fact]
    public void A_newer_format_version_is_not_read_as_this_one()
    {
        WriteThree();
        Patch(file => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), HiddenWindowJournal.SchemaVersion + 1));

        Assert.Equal(JournalState.Corrupt, HiddenWindowJournal.Parse(File.ReadAllBytes(JournalPath)).State);
    }

    [Fact]
    public void Slots_grow_when_one_write_needs_more_than_a_slot()
    {
        var many = Enumerable.Range(1, 400).Select(i => Entry(i, new string('x', 200))).ToList(); // About 100 KB of JSON.
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1000)]);

        journal.Record(many);

        Assert.Equal(401, Reload().Entries.Count);
        Assert.True(HiddenWindowJournal.Parse(ReadShared()).SlotBytes >= 256 * 1024);
        journal.Forget([Window(1000)]);
        Assert.Equal(400, Reload().Entries.Count);
    }

    [Fact]
    public void Slots_half_full_grow_on_Save_after_the_switch()
    {
        var entries = Enumerable.Range(1, 80).Select(i => Entry(i, new string('y', 200))).ToList(); // About 20 KB: over half of 32.
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record(entries);
        Assert.Equal(HiddenWindowJournal.InitialSlotBytes, HiddenWindowJournal.Parse(ReadShared()).SlotBytes);

        journal.Save();

        var image = HiddenWindowJournal.Parse(ReadShared());
        Assert.Equal(2 * HiddenWindowJournal.InitialSlotBytes, image.SlotBytes);
        Assert.Equal(80, image.Entries.Count);
        journal.Forget([Window(1)]);
        Assert.Equal(79, Reload().Entries.Count);
    }

    [Fact]
    public void Growing_after_a_write_to_slot_B_keeps_it()
    {
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1)]); // A.
        journal.Record(Enumerable.Range(2, 80).Select(i => Entry(i, new string('z', 200)))); // B, over half full.

        journal.Save(); // Grows: B's content moves to A.

        var image = HiddenWindowJournal.Parse(ReadShared());
        Assert.Equal(0, image.ActiveSlot);
        Assert.Equal(81, image.Entries.Count);
    }

    [Fact]
    public void An_old_json_journal_is_read_once_into_the_new_file()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(LegacyPath, """
            {
              "schemaVersion": 1,
              "windows": [
                { "handle": 1, "processId": 1001, "processStartTicks": 42, "title": "Notepad" }
              ]
            }
            """);

        using (var journal = new HiddenWindowJournal(JournalPath))
        {
            Assert.Equal([Window(1)], journal.Windows);
            Assert.False(File.Exists(LegacyPath));
        }

        Assert.Equal("Notepad", Assert.Single(Reload().Entries).Title);
    }

    [Fact]
    public void A_corrupt_old_json_journal_is_quarantined()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(LegacyPath, "{ not json");

        using var journal = new HiddenWindowJournal(JournalPath);

        Assert.Empty(journal.Entries);
        Assert.NotNull(journal.QuarantinedPath);
        Assert.Equal("{ not json", File.ReadAllText(journal.QuarantinedPath));
        Assert.False(File.Exists(LegacyPath));
    }

    [Fact]
    public void Checksum_is_crc32c()
    {
        Assert.Equal(0xE3069283u, HiddenWindowJournal.Checksum("123456789"u8)); // The standard check value.
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static WindowId Window(int n) => new(n, ProcessId: 1000 + n, ProcessStartTicks: 42);

    private static JournalEntry Entry(int n, string? title = null) => JournalEntry.For(Window(n), title);

    /// <summary>Reads the file as another process would: the entries a new instance would load.</summary>
    private Reading Reload() => new(HiddenWindowJournal.Parse(ReadShared()).Entries);

    private byte[] ReadShared()
    {
        using var stream = new FileStream(JournalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Three writes, then closed: slot A holds windows 1–3 (sequence 3), slot B windows 1–2 (sequence 2).</summary>
    private void WriteThree()
    {
        using var journal = new HiddenWindowJournal(JournalPath);
        journal.Record([Entry(1)]);
        journal.Record([Entry(2)]);
        journal.Record([Entry(3)]);
    }

    private void Patch(Action<byte[]> change)
    {
        byte[] file = File.ReadAllBytes(JournalPath);
        change(file);
        File.WriteAllBytes(JournalPath, file);
    }

    private sealed record Reading(IReadOnlyList<JournalEntry> Entries)
    {
        public IEnumerable<WindowId> Windows => Entries.Select(e => e.Window);
    }
}

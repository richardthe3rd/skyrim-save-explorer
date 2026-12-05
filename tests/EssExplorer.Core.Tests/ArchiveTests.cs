using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.GameData;

namespace EssExplorer.Core.Tests;

/// <summary>BSA archives built from UESP's Archive File Format page, and LZ4 frames from the lz4 tool.</summary>
public class ArchiveTests
{
    // "hello hello hello hello world" × 3, compressed by lz4 4.x (python-lz4 frame.compress with a
    // stored content size and a content checksum).
    private static readonly byte[] HelloFrame = Convert.FromHexString(
        "04224d186c405700000000000000f81e0000006e68656c6c6f2006005e776f726c6417000212000f1d000a50776f726c640000000056204dd2");

    private static readonly byte[] Hello = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("hello hello hello hello world", 3)));

    // "Iron Sword\0" × 3, with block checksums and no content size.
    private static readonly byte[] SwordFrame = Convert.FromHexString(
        "04224d187040ad14000000bd49726f6e2053776f7264000b0050776f726400662c143600000000");

    private static byte[] U32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }

    [Fact]
    public void LZ4_frames_decompress()
    {
        Assert.Equal(Hello, Lz4Frame.Decompress(HelloFrame, Hello.Length));
        Assert.Equal("Iron Sword\0Iron Sword\0Iron Sword\0"u8.ToArray(), Lz4Frame.Decompress(SwordFrame, 33));

        // A block stored uncompressed has the high bit of its size set.
        byte[] stored = [.. U32(0x184D2204), 0x40, 0x40, 0x00, .. U32(0x80000003), .. "abc"u8, .. U32(0)];
        Assert.Equal("abc"u8.ToArray(), Lz4Frame.Decompress(stored, 3));
    }

    /// <summary>One file in an archive: folder, name, the bytes stored, and whether the size has bit 0x40000000.</summary>
    private sealed record Entry(string Folder, string Name, byte[] Stored, bool Flip = false);

    // Header (36): "BSA\0", version, 36, archive flags, folder count, file count, total folder name
    // length (with zeros, without length bytes), total file name length (with zeros), file flags
    // (uint16), padding. Folder records: hash (8), count (4), [v105 padding 4], offset (4), [v105 padding 4].
    // File record blocks: folder bzstring, then hash (8), size (4), offset from the archive start (4).
    // Then the file names, then the file data.
    private static byte[] Archive(uint version, uint flags, params Entry[] entries)
    {
        var folders = entries.GroupBy(e => e.Folder).ToList();
        var folderNames = folders.Sum(f => f.Key.Length + 1);
        var fileNames = entries.Sum(e => e.Name.Length + 1);
        var folderRecordSize = version == 105 ? 24 : 16;
        var dataStart = 36 + (folders.Count * folderRecordSize) + folders.Count + folderNames + (entries.Length * 16) + fileNames;

        var output = new List<byte>();
        output.AddRange("BSA\0"u8.ToArray());
        foreach (var v in new uint[] { version, 36, flags, (uint)folders.Count, (uint)entries.Length, (uint)folderNames, (uint)fileNames })
        {
            output.AddRange(U32(v));
        }

        output.AddRange(new byte[4]); // file flags, padding
        foreach (var f in folders)
        {
            output.AddRange(new byte[8]);
            output.AddRange(U32((uint)f.Count()));
            if (version == 105)
            {
                output.AddRange(new byte[4]);
            }

            output.AddRange(U32(0)); // offset: not needed to read the archive front to back
            if (version == 105)
            {
                output.AddRange(new byte[4]);
            }
        }

        var at = (uint)dataStart;
        var data = new List<byte>();
        foreach (var f in folders)
        {
            output.Add((byte)(f.Key.Length + 1));
            output.AddRange([.. Encoding.ASCII.GetBytes(f.Key), 0]);
            foreach (var e in f)
            {
                var block = (flags & 0x100) != 0 ? [(byte)(f.Key.Length + 1 + e.Name.Length), .. Encoding.ASCII.GetBytes($@"{f.Key}\{e.Name}"), .. e.Stored] : e.Stored;
                output.AddRange(new byte[8]);
                output.AddRange(U32((uint)block.Length | (e.Flip ? 0x40000000u : 0)));
                output.AddRange(U32(at));
                at += (uint)block.Length;
                data.AddRange(block);
            }
        }

        foreach (var f in folders)
        {
            foreach (var e in f)
            {
                output.AddRange([.. Encoding.ASCII.GetBytes(e.Name), 0]);
            }
        }

        Assert.Equal(dataStart, output.Count);
        return [.. output, .. data];
    }

    private static BsaArchive Open(byte[] bytes) => BsaArchive.Read(() => new MemoryStream(bytes));

    private static byte[] ReadAll(Stream? s)
    {
        using var stream = s ?? throw new InvalidOperationException("missing");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    [Fact]
    public void An_SE_archive_holds_LZ4_compressed_strings()
    {
        // Flags: names (0x1, 0x2), compressed by default (0x4), embedded file names (0x100).
        var bsa = Open(Archive(105, 0x1 | 0x2 | 0x4 | 0x100,
            new Entry("strings", "skyrim_english.strings", [.. U32((uint)Hello.Length), .. HelloFrame]),
            new Entry("strings", "plain.txt", "abc"u8.ToArray(), Flip: true)));

        Assert.Equal(Hello, ReadAll(bsa.Open(@"Strings\Skyrim_English.STRINGS")));
        Assert.Equal("abc"u8.ToArray(), ReadAll(bsa.Open("strings/plain.txt")));
        Assert.Null(bsa.Open(@"strings\missing.strings"));
    }

    [Fact]
    public void A_v104_archive_uses_zlib()
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(Hello);
        }

        // Not compressed by default; bit 0x40000000 marks the one compressed file.
        var bsa = Open(Archive(104, 0x1 | 0x2,
            new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), .. packed.ToArray()], Flip: true),
            new Entry(@"meshes\x", "b.nif", "nif"u8.ToArray())));

        Assert.Equal(Hello, ReadAll(bsa.Open(@"strings\a.strings")));
        Assert.Equal("nif"u8.ToArray(), ReadAll(bsa.Open(@"meshes\x\b.nif")));
    }

    private sealed class Files(Dictionary<string, byte[]> files) : IDataFiles
    {
        public Stream? Open(string relativePath) =>
            files.FirstOrDefault(f => string.Equals(f.Key, relativePath, StringComparison.OrdinalIgnoreCase)).Value is { } b ? new MemoryStream(b) : null;
    }

    [Fact]
    public void Loose_files_override_archives_and_later_archives_override_earlier()
    {
        var files = new Files(new()
        {
            ["Skyrim - Interface.bsa"] = Archive(105, 0x3, new Entry("strings", "skyrim_english.strings", "old"u8.ToArray()), new Entry("strings", "x.strings", "interface"u8.ToArray())),
            ["Skyrim - Patch.bsa"] = Archive(105, 0x3, new Entry("strings", "skyrim_english.strings", "new"u8.ToArray())),
            ["ccMod.bsa"] = Archive(104, 0x3, new Entry("strings", "ccmod_english.strings", "cc"u8.ToArray())),
            ["Broken.bsa"] = [1, 2, 3],
            [@"Strings\Loose_English.STRINGS"] = "loose"u8.ToArray(),
        });

        var data = GameDataFiles.WithArchives(files, ["Skyrim.esm", "Broken.esp", "ccMod.esl"]);

        Assert.Equal("new"u8.ToArray(), ReadAll(data.Open(@"Strings\Skyrim_English.STRINGS")));
        Assert.Equal("interface"u8.ToArray(), ReadAll(data.Open(@"Strings\x.strings")));
        Assert.Equal("cc"u8.ToArray(), ReadAll(data.Open(@"Strings\ccMod_English.STRINGS")));
        Assert.Equal("loose"u8.ToArray(), ReadAll(data.Open(@"Strings\Loose_English.STRINGS")));
    }

    [Fact]
    public void A_damaged_file_in_one_archive_is_read_from_the_next()
    {
        var damaged = Archive(105, 0x1 | 0x2 | 0x4, new Entry("strings", "skyrim_english.strings", [.. U32((uint)Hello.Length), .. HelloFrame]));
        damaged[^20] ^= 0xFF; // inside the LZ4 frame
        var files = new Files(new()
        {
            ["Skyrim - Patch.bsa"] = damaged,
            ["Skyrim - Interface.bsa"] = Archive(105, 0x3, new Entry("strings", "skyrim_english.strings", "interface"u8.ToArray())),
        });

        var data = GameDataFiles.WithArchives(files, ["Skyrim.esm"]);

        Assert.Equal("interface"u8.ToArray(), ReadAll(data.Open(@"Strings\Skyrim_English.STRINGS")));
    }

    [Fact]
    public void A_file_no_source_can_read_is_the_first_error()
    {
        var damaged = Archive(105, 0x1 | 0x2 | 0x4, new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), .. HelloFrame]));
        damaged[^20] ^= 0xFF;
        var data = new LayeredDataFiles(new Files([]), Open(damaged));

        Assert.Throws<DecodeException>(() => data.Open(@"strings\a.strings"));
        Assert.Null(data.Open(@"strings\b.strings"));
    }

    public static TheoryData<string, byte[]> Malformed()
    {
        var good = Archive(105, 0x1 | 0x2 | 0x4, new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), .. HelloFrame]));
        var version = good.ToArray();
        version[4] = 103;
        var badFrame = good.ToArray();
        badFrame[^20] ^= 0xFF;
        var pastEnd = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(pastEnd.AsSpan(36 + 24 + 1 + 8 + 8 + 4), 0x00FFFFFF); // file offset
        var lying = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(lying.AsSpan(good.Length - HelloFrame.Length - 4), 1 << 30); // original size
        return new()
        {
            { "not an archive", [.. "BSB\0"u8, .. new byte[32]] },
            { "version 103", version },
            { "directory cut short", good[..50] },
            { "damaged LZ4", badFrame },
            { "file past the end", pastEnd },
            { "huge original size", lying },
            { "Xbox 360", Archive(105, 0x3 | 0x40, new Entry("a", "b", [1])) },
        };
    }

    [Theory]
    [MemberData(nameof(Malformed))]
    public void A_damaged_archive_is_a_DecodeException(string what, byte[] bytes)
    {
        Assert.NotNull(what);
        Assert.Throws<DecodeException>(() => ReadAll(Open(bytes).Open(@"strings\a.strings")));
    }
}

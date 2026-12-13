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

    // Frame header: magic, FLG (version 01 in bits 7-6), BD, header checksum; then blocks and the end mark.
    private static byte[] Frame(byte flg, params byte[][] blocks) =>
        [.. U32(0x184D2204), flg, 0x40, .. new byte[(flg & 0x01) != 0 ? 4 : 0], 0x00, .. blocks.SelectMany(b => b), .. U32(0)];

    private static byte[] Stored(string text) => [.. U32(0x80000000u | (uint)text.Length), .. Encoding.ASCII.GetBytes(text)];

    public static TheoryData<string, byte[], int, string> BadFrames() => new()
    {
        { "wrong magic", [.. U32(0x184D2205), 0x40, 0x40, 0x00, .. U32(0)], 0, "not an LZ4 frame" },
        { "version 2", Frame(0x80, Stored("abc")), 3, "LZ4 frame version 2 is not supported" },
        { "dictionary ID", Frame(0x41, Stored("abc")), 3, "with a dictionary are not supported" },
        { "negative size", Frame(0x40, Stored("abc")), -1, "cannot reach -1 bytes" },
        { "size the input cannot reach", Frame(0x40, Stored("abc")), int.MaxValue, "cannot reach" },
        { "stored block past the size", Frame(0x40, Stored("abc")), 2, "larger than the archive says" },
        { "output short of the size", Frame(0x40, Stored("abc")), 4, "LZ4 output 3 bytes, the archive says 4" },
        { "no end mark", Frame(0x40, Stored("abc"))[..^4], 3, "" },
        { "block past the input", [.. U32(0x184D2204), 0x40, 0x40, 0x00, .. U32(0x80000010), .. "abc"u8], 16, "" },
    };

    [Theory]
    [MemberData(nameof(BadFrames))]
    public void A_bad_LZ4_frame_is_a_DecodeException_that_says_why(string what, byte[] frame, int expectedSize, string message)
    {
        Assert.NotNull(what);
        var e = Assert.Throws<DecodeException>(() => Lz4Frame.Decompress(frame, expectedSize));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_LZ4_frame_with_content_size_and_block_checksums_skips_both()
    {
        // FLG 0x58: version 01, block checksums (0x10), content size (0x08). Checksums are not verified.
        byte[] frame = [.. U32(0x184D2204), 0x58, 0x40, .. new byte[8], 0x00, .. Stored("abc"), .. U32(0xDEADBEEF), .. U32(0)];
        Assert.Equal("abc"u8.ToArray(), Lz4Frame.Decompress(frame, 3));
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
        var withFolderNames = (flags & 0x1) != 0;
        var folderNames = withFolderNames ? folders.Sum(f => f.Key.Length + 1) : 0;
        var fileNames = entries.Sum(e => e.Name.Length + 1);
        var folderRecordSize = version == 105 ? 24 : 16;
        var dataStart = 36 + (folders.Count * folderRecordSize) + (withFolderNames ? folders.Count : 0) + folderNames + (entries.Length * 16) + fileNames;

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
            if (withFolderNames)
            {
                output.Add((byte)(f.Key.Length + 1));
                output.AddRange([.. Encoding.ASCII.GetBytes(f.Key), 0]);
            }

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
        var magic = good.ToArray();
        magic[2] = (byte)'B'; // "BSB\0", the rest well formed
        var folderOffset = good.ToArray();
        folderOffset[8] = 40;
        var fileCount = good.ToArray();
        fileCount[20] = 2; // the header says two files, the folder holds one
        var namesCut = good.ToArray();
        namesCut[good.Length - HelloFrame.Length - 4 - 1] = (byte)'x'; // the last file name's terminating zero
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(Hello);
        }

        return new()
        {
            { "not an archive", [.. "BSB\0"u8, .. new byte[32]] },
            { "folder records not at 36", folderOffset },
            { "file count disagrees", fileCount },
            { "no file names", Archive(105, 0x1 | 0x4, new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), .. HelloFrame])) },
            { "file names end early", namesCut },
            { "damaged zlib", Archive(104, 0x1 | 0x2 | 0x4, new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), 0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF])) },
            { "zlib cut short", Archive(104, 0x1 | 0x2 | 0x4, new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), .. packed.ToArray()[..^8]])) },
            { "version 103", version },
            { "directory cut short", good[..50] },
            { "damaged LZ4", badFrame },
            { "file past the end", pastEnd },
            { "huge original size (LZ4)", lying },
            { "original size past the limit (zlib)", Archive(104, 0x1 | 0x2 | 0x4, new Entry("strings", "a.strings", [.. U32(uint.MaxValue), 0x78, 0x9C, 0x03, 0x00])) },
            { "wrong magic", magic },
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

    /// <summary>A stream that cannot seek, as a browser file or a network download would be.</summary>
    private sealed class ForwardOnly(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void An_archive_reads_from_a_stream_that_cannot_seek()
    {
        var bytes = Archive(105, 0x1 | 0x2 | 0x4,
            new Entry("strings", "a.strings", [.. U32((uint)Hello.Length), .. HelloFrame]),
            new Entry("strings", "b.txt", "abc"u8.ToArray(), Flip: true));
        var bsa = BsaArchive.Read(() => new ForwardOnly(bytes));

        Assert.Equal("abc"u8.ToArray(), ReadAll(bsa.Open(@"strings\b.txt"))); // the file after another: skipped up to by reading
        Assert.Equal(Hello, ReadAll(bsa.Open(@"strings\a.strings")));
        Assert.Equal([@"strings\a.strings", @"strings\b.txt"], bsa.Paths.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_archive_without_folder_names_finds_its_files_by_name_alone()
    {
        var bsa = Open(Archive(105, 0x2, new Entry("", "a.txt", "abc"u8.ToArray())));

        Assert.Equal(["a.txt"], bsa.Paths);
        Assert.Equal("abc"u8.ToArray(), ReadAll(bsa.Open("A.TXT")));
    }

    [Fact]
    public void A_directory_that_reaches_the_archive_s_last_byte_is_read()
    {
        // Only empty files: no file data follows the directory.
        var bsa = Open(Archive(105, 0x3, new Entry("a", "empty.txt", [])));

        Assert.Empty(ReadAll(bsa.Open(@"a\empty.txt")));
    }

    [Fact]
    public void A_later_plugin_s_archive_overrides_an_earlier_one()
    {
        var files = new Files(new()
        {
            ["First.bsa"] = Archive(105, 0x3, new Entry("a", "x.txt", "first"u8.ToArray())),
            ["Second.bsa"] = Archive(105, 0x3, new Entry("a", "x.txt", "second"u8.ToArray())),
        });

        Assert.Equal("second"u8.ToArray(), ReadAll(GameDataFiles.WithArchives(files, ["First.esp", "Second.esp"]).Open(@"a\x.txt")));
        Assert.Equal("first"u8.ToArray(), ReadAll(GameDataFiles.WithArchives(files, ["Second.esp", "First.esp"]).Open(@"a\x.txt")));
    }

    private sealed class Failing(string message) : IDataFiles
    {
        public Stream? Open(string relativePath) => throw new IOException(message);
    }

    [Fact]
    public void When_every_source_fails_the_first_source_s_error_is_thrown()
    {
        var data = new LayeredDataFiles(new Failing("first"), new Failing("second"));

        Assert.Equal("first", Assert.Throws<IOException>(() => data.Open("a.txt")).Message);
    }

    public static TheoryData<string, byte[]> CutShort()
    {
        var good = Archive(105, 0x1 | 0x2, new Entry("strings", "a.strings", "abcdefgh"u8.ToArray()));
        byte[] huge = [.. "BSA\0"u8, .. U32(105), .. U32(36), .. U32(0x3), .. U32(0x10000000), .. U32(0), .. U32(0), .. U32(0), .. new byte[4]];
        return new()
        {
            { "directory cut short", good[..50] },
            { "file data cut short", good[..^3] },
            { "a directory larger than any archive", huge },
        };
    }

    [Fact]
    public void A_file_larger_than_the_limit_is_refused_before_it_is_read_from_a_stream_that_cannot_seek()
    {
        // With no length to check against, only the size limit stops a 1 GB read of a file that is not there.
        var bytes = Archive(105, 0x1 | 0x2, new Entry("strings", "a.strings", "abc"u8.ToArray()));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36 + 24 + 1 + 8 + 8), 0x3FFFFFFF); // file size
        var archive = BsaArchive.Read(() => new ForwardOnly(bytes));

        var e = Assert.Throws<DecodeException>(() => archive.Open(@"strings\a.strings"));
        Assert.Contains("runs past the archive", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(CutShort))]
    public void A_damaged_archive_in_a_stream_that_cannot_seek_is_a_DecodeException(string what, byte[] bytes)
    {
        // No length to check against: the reads themselves must fail cleanly.
        Assert.NotNull(what);
        Assert.Throws<DecodeException>(() => ReadAll(BsaArchive.Read(() => new ForwardOnly(bytes)).Open(@"strings\a.strings")));
    }
}

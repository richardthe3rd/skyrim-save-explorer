using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Tests.EssBuild;

namespace EssExplorer.Core.Tests;

/// <summary>
/// File structure checks in <see cref="SaveFileReader"/> and <see cref="SaveSummaryReader"/> on
/// synthetic saves (EssBuild): the header size, compression, zlib bodies and the global data tables.
/// Each changes one thing in an otherwise valid file and checks the exact error.
/// </summary>
public class SaveFileTests
{
    private const int HeaderSizeOffset = 13; // after "TESV_SAVEGAME"

    private static DecodeException Fails(Action action, string contains)
    {
        var e = Assert.Throws<DecodeException>(action);
        Assert.Contains(contains, e.Message, StringComparison.Ordinal);
        return e;
    }

    /// <summary>Overwrite the only occurrence of <paramref name="find"/> in <paramref name="blob"/>.</summary>
    private static byte[] Patch(byte[] blob, byte[] find, byte[] replace)
    {
        var at = blob.AsSpan().IndexOf(find);
        Assert.True(at >= 0 && blob.AsSpan(at + 1).IndexOf(find) < 0, "pattern must occur once");
        var copy = (byte[])blob.Clone();
        replace.CopyTo(copy, at);
        return copy;
    }

    [Fact]
    public void Header_size_must_match_the_header_read()
    {
        var blob = Build();
        var size = BitConverter.ToUInt32(blob, HeaderSizeOffset);
        U32(size + 1).CopyTo(blob, HeaderSizeOffset);
        Fails(() => SaveFileReader.DecodeFile(blob), $"header is {size} bytes, headerSize says {size + 1}");
    }

    [Fact]
    public void Header_size_under_four_still_reports_the_mismatch()
    {
        var blob = Build();
        U32(3).CopyTo(blob, HeaderSizeOffset);
        Fails(() => SaveFileReader.DecodeFile(blob), "headerSize says 3");
    }

    [Theory]
    [InlineData(11u, "header version 11: only SE/AE (12) is supported")]
    [InlineData(13u, "header version 13: only SE/AE (12) is supported")]
    [InlineData(7u, "header version 7 (a Skyrim Legendary Edition save)")]
    [InlineData(6u, "header version 6: only")]
    [InlineData(10u, "header version 10: only")]
    public void Only_header_version_12_is_read(uint version, string message)
    {
        var blob = Build();
        U32(version).CopyTo(blob, HeaderSizeOffset + 4);
        Fails(() => SaveFileReader.DecodeFile(blob), message);
    }

    [Fact]
    public void Header_fields_are_read_in_order()
    {
        var h = SaveFileReader.DecodeFile(Build(filetime: 0x0123456789ABCDEF)).Header;
        Assert.Equal(
            (12u, 7u, "Aldric", 10u, "Whiterun", "001.02.03", "BretonRace", (ushort)0, 1.0, 2.0, 0x0123456789ABCDEFUL, 0u, 0u, (ushort)0),
            (h.Version, h.SaveNumber, h.PlayerName, h.PlayerLevel, h.PlayerLocation, h.GameDate, h.PlayerRaceEditorId,
             h.PlayerSex, h.PlayerCurExp, h.PlayerLvlUpExp, h.Filetime, h.ShotWidth, h.ShotHeight, h.CompressionType));
    }

    [Fact]
    public void Unknown_compression_type_is_refused()
    {
        Fails(() => SaveFileReader.DecodeFile(Build(compressionType: 3, bodyTransform: b => b)), "unknown compressionType 3");
    }

    [Fact]
    public void Compressed_body_must_be_followed_by_nothing()
    {
        var blob = Cat(Build(compressionType: 2, bodyTransform: Lz4Literals), [0]);
        Fails(() => SaveFileReader.DecodeFile(blob), "1 unread bytes");
    }

    [Fact]
    public void Inflate_returns_exactly_the_declared_size()
    {
        var data = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        Assert.Equal(data, SaveFileReader.Inflate(Zlib(data), 100, "t"));
        Fails(() => SaveFileReader.Inflate(Zlib(data), 101, "t"), "t: zlib: inflated to 100 bytes, expected 101");
        Fails(() => SaveFileReader.Inflate(Zlib(data), 99, "t"), "t: zlib stream does not end at the declared 99 bytes");
        Fails(() => SaveFileReader.Inflate(Zlib(data), -1, "t"), "t: declared inflated size -1");
    }

    [Fact]
    public void Inflate_refuses_a_size_the_input_cannot_reach()
    {
        // 11 bytes of zlib may declare at most 11 * 1032 + 64 = 11,416 bytes.
        var packed = Zlib(new byte[5]);
        Assert.Equal(11, packed.Length);
        var limit = (11 * 1032) + 64;
        Fails(() => SaveFileReader.Inflate(packed, limit + 1, "t"), $"t: zlib: declared size {limit + 1} cannot come from 11 bytes");
        Fails(() => SaveFileReader.Inflate(packed, limit, "t"), "inflated to 5 bytes"); // allowed, then too short
    }

    [Fact]
    public void Inflate_of_bytes_that_are_not_zlib_is_a_decode_error()
    {
        Fails(() => SaveFileReader.Inflate([0x12, 0x34, 0x56, 0x78], 10, "t"), "t: zlib: ");
    }

    [Fact]
    public void Global_data_type_outside_its_table_is_refused()
    {
        // Table 2 holds types 100-114; the synthetic save's one entry is 109 (two empty vsval lists).
        var blob = Patch(Build(), Cat(U32(109), U32(2), [0, 0]), Cat(U32(99), U32(2), [0, 0]));
        Fails(() => SaveFileReader.DecodeFile(blob), "globalDataTable2: global data type 99 outside 100-114");
        var high = Patch(Build(), Cat(U32(109), U32(2), [0, 0]), Cat(U32(115), U32(2), [0, 0]));
        Fails(() => SaveFileReader.DecodeFile(high), "global data type 115 outside 100-114");
        var edge = Patch(Build(), Cat(U32(109), U32(2), [0, 0]), Cat(U32(114), U32(2), [0, 0]));
        Assert.Contains(114u, SaveFileReader.DecodeFile(edge).GlobalData.Keys);
    }

    [Fact]
    public void A_global_data_type_may_appear_only_once()
    {
        var blob = Patch(Build(), Cat(U32(1001), U32(0), U32(1002)), Cat(U32(1000), U32(0), U32(1002)));
        Fails(() => SaveFileReader.DecodeFile(blob), "global data type 1000 appears twice");
    }

    [Fact]
    public void Summary_of_a_file_cut_inside_the_screenshot_says_how_much_was_read()
    {
        var hdr = Cat(
            U32(12), U32(7), WString("A"), U32(1), WString("B"), WString("C"), WString("D"),
            U16(0), F32(0), F32(0), U64(0), U32(2), U32(2), U16(0));
        var blob = Cat("TESV_SAVEGAME"u8.ToArray(), U32((uint)hdr.Length), hdr, new byte[10]);
        Fails(() => SaveSummaryReader.Read(new MemoryStream(blob)), "file ends after 10 of 16 bytes (header or screenshot)");
        Fails(() => SaveSummaryReader.Read(new MemoryStream(blob[..20])), "file ends after 3 of");
    }

    [Fact]
    public void Summary_of_an_absurd_header_size_reports_what_the_full_reader_finds()
    {
        var blob = Build();
        U32(64 * 1024 + 1).CopyTo(blob, HeaderSizeOffset);
        Assert.Throws<DecodeException>(() => SaveSummaryReader.Read(new MemoryStream(blob)));
    }
}

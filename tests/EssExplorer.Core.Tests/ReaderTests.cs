using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Tests.EssBuild;

namespace EssExplorer.Core.Tests;

/// <summary>
/// <see cref="Reader"/> on hand-made bytes: little-endian widths and signs (UESP, File Format
/// Conventions), where each read leaves the cursor, and the bounds at exactly the last byte.
/// </summary>
public class ReaderTests
{
    private static DecodeException Fails(Action action, string contains)
    {
        var e = Assert.Throws<DecodeException>(action);
        Assert.Contains(contains, e.Message, StringComparison.Ordinal);
        return e;
    }

    [Fact]
    public void Integers_are_little_endian_and_signed_where_named()
    {
        var r = new Reader([0xFF, 0xFE, 0x01, 0x02, 0xFE, 0xFF, 0x01, 0x02, 0x03, 0x04, 0xFE, 0xFF, 0xFF, 0xFF]);
        Assert.Equal(0xFF, r.UInt8());
        Assert.Equal(-2, r.Int8());
        Assert.Equal(0x0201, r.UInt16());
        Assert.Equal(-2, r.Int16());
        Assert.Equal(0x04030201u, r.UInt32());
        Assert.Equal(-2, r.Int32());
        Assert.True(r.AtEnd);
    }

    [Fact]
    public void Unsigned_reads_keep_the_top_bit()
    {
        Assert.Equal(0xFFFE, new Reader(U16(0xFFFE)).UInt16());
        Assert.Equal(0xFFFFFFFEu, new Reader(U32(0xFFFFFFFE)).UInt32());
        Assert.Equal(0x8877665544332211UL, new Reader([0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88]).UInt64());
    }

    [Fact]
    public void Float32_is_single_precision_widened()
    {
        var r = new Reader(F32s(1.5f, -0.1f));
        Assert.Equal(1.5, r.Float32());
        Assert.Equal((double)-0.1f, r.Float32());
        Assert.NotEqual(-0.1, (double)-0.1f); // widened, not re-rounded to the nearest double
    }

    [Fact]
    public void Floats_reads_n_values_in_order_and_checks_room_first()
    {
        var r = new Reader(F32s(1, 2, 3));
        Assert.Equal([1.0, 2.0], r.Floats(2));
        Assert.Equal(8, r.Pos);
        Assert.Empty(new Reader([]).Floats(0));
        var short1 = new Reader(F32s(1, 2));
        Fails(() => short1.Floats(3), "need 12 bytes, 8 left");
        Assert.Equal(0, short1.Pos); // nothing read before the check
    }

    [Fact]
    public void Bytes_copies_and_advances()
    {
        byte[] data = [1, 2, 3, 4];
        var r = new Reader(data, pos: 1);
        var got = r.Bytes(2);
        Assert.Equal([2, 3], got);
        Assert.Equal(3, r.Pos);
        got[0] = 99;
        Assert.Equal(2, data[1]); // a copy
        Assert.Empty(r.Bytes(0));
        Fails(() => r.Bytes(2), "need 2 bytes, 1 left");
        Fails(() => r.Bytes(-1), "need -1 bytes");
    }

    [Fact]
    public void A_read_that_ends_on_the_last_byte_succeeds_and_one_more_fails()
    {
        var r = new Reader([1, 2, 3, 4]);
        Assert.Equal(4, r.Remaining);
        Assert.False(r.AtEnd);
        r.UInt32();
        Assert.Equal(0, r.Remaining);
        Assert.True(r.AtEnd);
        r.ExpectEnd();
        Fails(() => r.UInt8(), "need 1 bytes, 0 left");
    }

    [Fact]
    public void End_bounds_the_reader_inside_a_larger_buffer()
    {
        var r = new Reader([1, 2, 3, 4, 5, 6], pos: 2, end: 4);
        Assert.Equal(2, r.Remaining);
        Assert.Equal(0x0403, r.UInt16());
        Assert.True(r.AtEnd);
        Fails(() => r.UInt8(), "need 1 bytes");
    }

    [Fact]
    public void ExpectEnd_counts_the_bytes_left()
    {
        var r = new Reader([1, 2, 3]);
        r.UInt8();
        Fails(r.ExpectEnd, "2 unread bytes");
    }

    [Fact]
    public void Sub_reads_a_slice_and_moves_the_parent_past_it()
    {
        var r = new Reader([1, 2, 3, 4, 5], pos: 1, @base: 0x100, context: "outer");
        var sub = r.Sub(3, "inner");
        Assert.Equal(4, r.Pos);
        Assert.Equal((1, 4, "inner", 0x100L), (sub.Pos, sub.End, sub.Context, sub.Base));
        Assert.Equal(2, sub.UInt8());
        sub.UInt16();
        var e = Fails(() => sub.UInt8(), "in inner");
        Assert.EndsWith("at offset 0x104", e.Message, StringComparison.Ordinal);
        Assert.Equal(5, r.UInt8());
        Fails(() => new Reader([1, 2]).Sub(3, "x"), "need 3 bytes, 2 left");
        Assert.True(new Reader([1, 2]).Sub(2, "x").Remaining == 2);
    }

    [Fact]
    public void Fork_is_independent_of_the_original()
    {
        var r = new Reader([1, 2, 3], pos: 1, end: 3, @base: 7, context: "c");
        var f = r.Fork();
        Assert.Equal((1, 3, 7L, "c"), (f.Pos, f.End, f.Base, f.Context));
        f.UInt8();
        Assert.Equal(1, r.Pos);
        Assert.Equal(2, f.Pos);
    }

    [Fact]
    public void Fail_without_a_context_names_only_the_offset()
    {
        var r = new Reader([0, 0, 0], pos: 2, @base: 0x10);
        Assert.Equal("bad at offset 0x12", r.Fail("bad").Message);
    }

    [Fact]
    public void WString_reads_exactly_its_length()
    {
        var r = new Reader(Cat(WString("ab"), [0x7A]));
        Assert.Equal("ab", r.WString());
        Assert.Equal(4, r.Pos);
        Assert.Equal("", new Reader(U16(0)).WString());
        Fails(() => new Reader(Cat(U16(3), [0x61, 0x62])).WString(), "need 3 bytes, 2 left");
    }

    [Fact]
    public void WString_maps_only_0x80_to_0x9F_through_the_windows_1252_table()
    {
        // 0x7F and 0xA0 are the same code point in Windows-1252 and Unicode; 0x80 and 0x9F are not.
        Assert.Equal("\u007F€Ÿ\u00A0ÿ", new Reader(Cat(U16(5), [0x7F, 0x80, 0x9F, 0xA0, 0xFF])).WString());
    }

    [Theory]
    [InlineData(0x00, 0)]
    [InlineData(0xFC, 63)] // the largest one-byte value
    [InlineData(0x01, 0)]
    [InlineData(0x02, 0)]
    public void VsVal_first_byte_decides_width(int b0, int value)
    {
        // Enough trailing zeros for any width; the position shows how many bytes were taken.
        var r = new Reader([(byte)b0, 0, 0, 0]);
        Assert.Equal(value, r.VsVal());
        Assert.Equal((b0 & 3) + 1, r.Pos);
    }

    [Fact]
    public void VsVal_wider_values_use_every_byte()
    {
        Assert.Equal(0x3FFF, new Reader([0xFD, 0xFF]).VsVal());
        Assert.Equal(0x3FFFFF, new Reader([0xFE, 0xFF, 0xFF]).VsVal());
        Assert.Equal(0x40, new Reader([0x01, 0x01]).VsVal());
        Assert.Equal(0x4000, new Reader([0x02, 0x00, 0x01]).VsVal());
        Assert.Equal(0x0040, new Reader([0x02, 0x01, 0x00]).VsVal());
    }

    [Fact]
    public void VsVal_that_runs_out_fails()
    {
        Fails(() => new Reader([0x01]).VsVal(), "need 1 bytes, 0 left");
        Fails(() => new Reader([0x02, 0x00]).VsVal(), "need 1 bytes, 0 left");
        Fails(() => new Reader([]).VsVal(), "need 1 bytes, 0 left");
    }

    [Fact]
    public void TryVsVal_advances_only_on_success()
    {
        var r = new Reader([0xFD, 0xFF, 0x02]);
        Assert.True(r.TryVsVal(out var v));
        Assert.Equal((0x3FFF, 2), (v, r.Pos));
        Assert.False(r.TryVsVal(out v)); // width 3, one byte left
        Assert.Equal(0, v);
        Assert.False(new Reader([]).TryVsVal(out _));
        Assert.False(new Reader([0x03, 0, 0, 0]).TryVsVal(out _));
        var exact = new Reader([0x02, 0x00, 0x01]);
        Assert.True(exact.TryVsVal(out v));
        Assert.Equal((0x4000, 3), (v, exact.Pos));
    }

    [Fact]
    public void RefIdRaw_is_three_bytes_big_endian()
    {
        var r = new Reader([0x41, 0xC0, 0xF2, 0x00]);
        Assert.Equal(0x41C0F2, r.RefIdRaw());
        Assert.Equal(3, r.Pos);
        Fails(() => new Reader([1, 2]).RefIdRaw(), "need 3 bytes, 2 left");
    }

    [Fact]
    public void Count_allows_items_that_exactly_fill_what_is_left()
    {
        var r = new Reader(new byte[12], pos: 4);
        Assert.Equal(2, r.Count(2, 4, "x"));
        Assert.Equal(0, r.Count(0, 4, "x"));
        Assert.Equal(4, r.Pos); // only checks
        Fails(() => r.Count(3, 3, "things"), "things count 3 cannot fit in 8 bytes");
    }
}

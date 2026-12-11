using EssExplorer.Core.Decoding;
using Record = EssExplorer.Core.Decoding.Record;

namespace EssExplorer.Core.Tests;

/// <summary>
/// RefIDs (UESP, Save File Format, RefID): the top two bits of the first byte are the type, the
/// other 22 bits the value. Checked at the edges of each type and of formIDArray. Also the values
/// a decode yields: <see cref="FormId"/> and <see cref="Record"/>.
/// </summary>
public class RefIdTests
{
    private static readonly RefIdResolver Resolver = new([0x02001234, 0xFE001816, 0x00ABCDEF]);

    [Theory]
    [InlineData(0x000000, 0x00000000u)] // type 0, value 0: the null form
    [InlineData(0x000001, 0x02001234u)] // formIDArray[0]
    [InlineData(0x000003, 0x00ABCDEFu)] // the last entry
    [InlineData(0x400000, 0x00000000u)] // type 1, value 0
    [InlineData(0x7FFFFF, 0x003FFFFFu)] // type 1: the value is the form ID, all 22 bits
    [InlineData(0x400014, 0x00000014u)]
    [InlineData(0x800000, 0xFF000000u)] // type 2: created, FF prefixed
    [InlineData(0xBFFFFF, 0xFF3FFFFFu)]
    public void Resolve_each_type(int raw, uint formId)
    {
        Assert.Equal(formId, Resolver.Resolve(raw));
        Assert.True(Resolver.TryResolve(raw, out var tried));
        Assert.Equal(formId, tried);
    }

    [Theory]
    [InlineData(0x000004, "RefID 000004: formIDArray index 4 out of range (3 entries)")]
    [InlineData(0x3FFFFF, "RefID 3FFFFF: formIDArray index 4194303 out of range (3 entries)")]
    [InlineData(0xC00000, "RefID C00000: type 3 is undocumented")]
    [InlineData(0xFFFFFF, "RefID FFFFFF: type 3 is undocumented")]
    public void Unresolvable_refids(int raw, string message)
    {
        Assert.Equal(message, Assert.Throws<DecodeException>(() => Resolver.Resolve(raw)).Message);
        Assert.False(Resolver.TryResolve(raw, out var tried));
        Assert.Equal(0u, tried);
    }

    [Fact]
    public void An_empty_form_id_array_resolves_only_the_null_form()
    {
        var empty = new RefIdResolver([]);
        Assert.Equal(0u, empty.Resolve(0));
        Assert.Throws<DecodeException>(() => empty.Resolve(1));
    }

    [Fact]
    public void Context_refid_reads_three_bytes_and_fails_with_the_reader_offset()
    {
        var ctx = new DecodeContext(Resolver);
        var r = new Reader([0x00, 0x00, 0x02, 0xC0, 0x00, 0x00], @base: 0x20, context: "thing");
        Assert.Equal(new FormId(0xFE001816), ctx.RefId(r));
        Assert.Equal(3, r.Pos);
        var e = Assert.Throws<DecodeException>(() => ctx.RefId(r));
        Assert.Equal("RefID C00000: type 3 is undocumented in thing at offset 0x26", e.Message);
    }

    [Fact]
    public void Context_tryrefid_fails_on_short_input_or_bad_refid()
    {
        var ctx = new DecodeContext(Resolver);
        var r = new Reader([0x40, 0x00, 0x14, 0x00, 0x00, 0x09, 0x00]);
        Assert.True(ctx.TryRefId(r, out var id));
        Assert.Equal(new FormId(0x14), id);
        Assert.False(ctx.TryRefId(r, out id)); // index 9 is past formIDArray
        Assert.Equal(default, id);
        Assert.False(ctx.TryRefId(new Reader([0x40, 0x00]), out _));
        Assert.True(ctx.TryRefId(new Reader([0x40, 0x00, 0x07]), out id)); // exactly three bytes
        Assert.Equal(new FormId(7), id);
    }

    [Fact]
    public void FormId_shows_as_eight_hex_digits_and_orders_by_value()
    {
        Assert.Equal("0001C0F2", new FormId(0x1C0F2).ToString());
        Assert.Equal("FF000010", new FormId(0xFF000010).ToString());
        Assert.True(new FormId(0).IsNull);
        Assert.False(new FormId(1).IsNull);
        var (a, b, a2) = (new FormId(1), new FormId(0xFF000000), new FormId(1));
        Assert.True(a < b && b > a && a <= b && b >= a && a <= a2 && a >= a2);
        Assert.False(a > b || b < a || a >= b || b <= a || a < a2 || a > a2);
        Assert.True(a.CompareTo(b) < 0 && b.CompareTo(a) > 0 && a.CompareTo(a2) == 0);
        Assert.Equal(0xFF000000u, (uint)b);
        Assert.Equal(0xFF000000u, b.ToUInt32());
    }

    [Fact]
    public void Record_keeps_insertion_order_and_update_overwrites()
    {
        var r = new Record { ["b"] = 1L, ["a"] = 2L };
        r.Update(new Record { ["a"] = 3L, ["c"] = null });
        Assert.Equal(["b", "a", "c"], r.Keys);
        Assert.Equal(3L, r.Get("a"));
        Assert.Null(r.Get("c"));
        Assert.Null(r.Get("missing"));
    }
}

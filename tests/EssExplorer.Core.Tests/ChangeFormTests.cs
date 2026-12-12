using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Decoding.ChangeFlags;
using static EssExplorer.Core.Tests.EssBuild;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Reference change form bodies (UESP, Save File Format/Change Forms) at the edges of their rules:
/// the initial type, which flags bring in the inventory and Havok parts, and when an Explosion is tried.
/// </summary>
public class ChangeFormTests
{
    private static DecodeContext Ctx() => new(new RefIdResolver([]));

    private static string J(object? value) => JsonOut.Dumps(value, null);

    // An Explosion as UESP lays it out: floats, refIDs, then a flag byte.
    private static readonly byte[] Explosion = Cat(Zeros(16 + 8 + 8 + 12 + 12 + 4), Repeat(R(1), 4), Zeros(4 + 4), [0]);

    [Theory]
    [InlineData(0xFF000000u, 0u, ChangeForms.InitialTypeCreated)] // the first created form ID
    [InlineData(0xFFFFFFFFu, CHANGE_REFR_PROMOTED, ChangeForms.InitialTypeCreated)] // created wins
    [InlineData(0xFEFFFFFFu, 0u, ChangeForms.InitialTypeNone)] // the last plugin form ID
    [InlineData(0x00001234u, CHANGE_REFR_PROMOTED, ChangeForms.InitialTypePromoted)]
    [InlineData(0x00001234u, CHANGE_REFR_CELL_CHANGED, ChangeForms.InitialTypePromoted)]
    [InlineData(0x00001234u, CHANGE_REFR_HAVOK_MOVE, ChangeForms.InitialTypeMoved)]
    [InlineData(0x00001234u, CHANGE_REFR_MOVE, ChangeForms.InitialTypeMoved)]
    public void Initial_type_follows_uesp_rules(uint formId, uint flags, int expected)
    {
        Assert.Equal(expected, ChangeForms.InitialType(formId, flags));
    }

    [Theory]
    [InlineData(CHANGE_REFR_INVENTORY)]
    [InlineData(CHANGE_REFR_LEVELED_INVENTORY)]
    public void Either_inventory_flag_brings_in_the_inventory(uint flag)
    {
        // vsval count 1; item refID, int32 count; vsval 0 extra data lists
        var body = Cat(VsVal(1), R(0x0F), I32(-3), VsVal(0));
        var output = ChangeForms.DecodeRefr(new Reader(body), 0x1234, flag, Ctx());
        Assert.Equal("""[{"item": "0000000F", "item_count": -3, "extra_datas": []}]""", J(output["inventory"]));
    }

    [Fact]
    public void Without_an_inventory_flag_there_is_no_inventory()
    {
        var output = ChangeForms.DecodeRefr(new Reader([]), 0x1234, 0, Ctx());
        Assert.False(output.ContainsKey("inventory"));
    }

    [Fact]
    public void An_explosion_is_tried_only_on_created_references()
    {
        // Initial type 4 (moved, not created): 27 bytes, then bytes that would fit an Explosion.
        var moved = Cat(R(0x3C), Zeros(24));
        Assert.Throws<DecodeException>(() => ChangeForms.DecodeRefr(new Reader(Cat(moved, Explosion)), 0x1234, CHANGE_REFR_MOVE, Ctx()));
        var output = ChangeForms.DecodeRefr(new Reader(Cat(moved, Explosion)), 0x1234, CHANGE_REFR_MOVE, Ctx(), strict: false);
        Assert.False(output.ContainsKey("explosion"));
        Assert.Equal(Explosion, (byte[])output["unparsed"]!);
    }

    [Fact]
    public void A_created_reference_with_nothing_left_has_no_explosion()
    {
        var created = Cat(R(0x3C), Zeros(24), [0], R(0x1234));
        var output = ChangeForms.DecodeRefr(new Reader(created), 0xFF000001, CHANGE_REFR_MOVE, Ctx());
        Assert.False(output.ContainsKey("explosion"));
    }

    [Fact]
    public void Achr_reads_the_havok_part_before_its_two_unknowns()
    {
        // HAVOK_MOVE makes the initial type 4 (27 bytes); then the Havok part (vsval length and bytes),
        // then unknownInteger and unknownData.
        var body = Cat(R(0x3C), Zeros(24), VsVal(2), [0xAB, 0xCD], U32(9), [1, 2, 3, 4]);
        var r = new Reader(body);
        var output = ChangeForms.DecodeAchrDocumented(r, 0x1234, CHANGE_REFR_HAVOK_MOVE, Ctx());
        Assert.Equal([0xAB, 0xCD], (byte[])output["havok"]!);
        Assert.Equal(9L, output["unknown_integer"]);
        Assert.True(r.AtEnd);
    }
}

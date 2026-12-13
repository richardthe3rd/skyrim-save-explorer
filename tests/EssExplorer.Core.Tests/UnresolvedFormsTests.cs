using EssExplorer.Core.Explorer;
using Record = EssExplorer.Core.Decoding.Record;

namespace EssExplorer.Core.Tests;

/// <summary>Finding the form IDs an explorer record shows without a name (heuristic, for diagnostics).</summary>
public class UnresolvedFormsTests
{
    [Fact]
    public void Hex_names_are_found_with_where_they_appear_and_raw_ID_fields_are_not()
    {
        var record = new Record
        {
            ["inventory"] = new List<object?>
            {
                new Record { ["item"] = "05000F77", ["id"] = "05000F77", ["count"] = 2L, ["owner"] = "00000007", ["owner_name"] = "Prisoner" },
                new Record { ["item"] = "Iron Sword", ["id"] = "00012EB7" },
                new Record { ["item"] = "05000F77", ["id"] = "05000F77" },
            },
            ["perks"] = new List<object?> { "0401CAEA r2", "Novice Destruction", "0401caea", "0401CAEA rx" },
            ["follower_quest_actors"] = new Record { ["000A2C94"] = new List<object?> { new Record { ["item"] = "FF000E3C" } } },
            ["position"] = new Record { ["worldspace"] = "0000003C", ["worldspace_name"] = "0000003C" },
        };

        var found = UnresolvedForms.Find(record);

        Assert.Equal([0x0000003Cu, 0x0401CAEAu, 0x05000F77u, 0xFF000E3Cu], found.Select(f => f.FormId));
        Assert.Equal([("inventory[].item", 2)], found.Single(f => f.FormId == 0x05000F77).Places);
        Assert.Equal([("perks[]", 1)], found.Single(f => f.FormId == 0x0401CAEA).Places); // lower case and a bad rank are not form IDs
        Assert.Equal([("follower_quest_actors.*[].item", 1)], found.Single(f => f.FormId == 0xFF000E3C).Places);
        Assert.Equal([("position.worldspace_name", 1)], found.Single(f => f.FormId == 0x3C).Places);
    }

    [Theory]
    [InlineData(0x05000F77u, "05 ccBGSSSE001-Fish.esm")]
    [InlineData(0xFE0019E6u, "FE:001 ccQDRSSE001-SurvivalMode.esl")]
    [InlineData(0xFF000E3Cu, "FF (created in the save, no plugin)")]
    [InlineData(0x09000001u, "09 (past the end of the plugin list)")]
    [InlineData(0x06000001u, "06 (past the end of the plugin list)")] // one past the last
    [InlineData(0xFE002001u, "FE:002 (past the end of the light plugin list)")] // one past the last
    public void The_owner_comes_from_the_load_order_slot(uint formId, string owner)
    {
        // UESP (Save File Format / RefID and Form ID): the top byte is the load order index; FE is a light plugin.
        List<string> plugins = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm", "ccBGSSSE001-Fish.esm"];
        Assert.Equal(owner, UnresolvedForms.Owner(formId, plugins, ["ccBGSSSE014-SpellPack01.esl", "ccQDRSSE001-SurvivalMode.esl"]));
    }

    [Fact]
    public void A_perk_rank_needs_digits_after_r()
    {
        var record = new Record { ["perks"] = new List<object?> { "0401CAE1 r2", "0401CAE2 r", "0401CAE3 rx", "0401CAE4 r12" } };

        Assert.Equal([0x0401CAE1u, 0x0401CAE4u], UnresolvedForms.Find(record).Select(f => f.FormId));
    }

    [Fact]
    public void Places_are_listed_in_order_and_raw_ID_keys_are_skipped()
    {
        var record = new Record
        {
            ["zeta"] = "00000A01",
            ["alpha"] = "00000A01",
            ["cell"] = "00000A02",
            ["faction"] = "00000A02",
            ["flags"] = "00000A02",
        };

        Assert.Equal([("alpha", 1), ("zeta", 1)], Assert.Single(UnresolvedForms.Find(record)).Places);
    }
}

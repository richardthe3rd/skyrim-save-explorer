using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>The values one save gives the Timeline: Save 7 with chosen fields replaced.</summary>
public class TimelineValuesTests
{
    private static readonly Lazy<ExplorerRecord> Save7 = new(() =>
        new ExplorerData().Read(Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single()));

    private static ExplorerRecord Chosen()
    {
        var saved = Save7.Value;
        return saved with
        {
            Header = saved.Header with { Level = 12 },
            Inventory =
            [
                new("Gold", TimelineValues.GoldId, 100),
                new("Item A", "00000A01", 7),
                new("Gold", TimelineValues.GoldId, 25, Owner: "00000B01"),
            ],
            Player = saved.Player! with
            {
                AttributesMaximum = new Dictionary<string, double> { ["Health"] = 150, ["Magicka"] = 210.5 },
                SkillsBase = new Dictionary<string, long> { ["Alchemy"] = 30, ["Destruction"] = 41 },
            },
            IngredientsKnown =
            [
                new("00000C01", "Ingredient A", 3, [new("Effect A", true), new("Effect B", true), new("Effect C", false), new("Effect D", false)]),
                new("00000C02", "Ingredient B", 1, [new("Effect A", true), new("Effect E", false), new("Effect F", false), new("Effect G", false)]),
            ],
            BooksRead = [new("00000D01", "Book A", SkillBook: false), new("00000D02", "Book B", SkillBook: true)],
            Stats = new Dictionary<string, long> { ["Stat A"] = 3, ["Level"] = 99, ["Alchemy"] = 5, ["Stat B"] = 8 },
        };
    }

    [Fact]
    public void Values_come_in_the_order_the_picker_lists_them()
    {
        var (values, _) = TimelineValues.From(Chosen());

        Assert.Equal(
            ["Level", "Gold carried", "Health maximum", "Magicka maximum", "Ingredient effects known", "Books read (records)", "Alchemy", "Destruction", "Stat A", "Stat B"],
            values.Keys);
    }

    [Fact]
    public void Each_value_is_read_from_its_part_of_the_record()
    {
        var (values, _) = TimelineValues.From(Chosen());

        Assert.Equal(12, values["Level"]);
        Assert.Equal(125, values["Gold carried"]); // every stack of gold, whoever owns it; nothing else
        Assert.Equal(150, values["Health maximum"]);
        Assert.Equal(210.5, values["Magicka maximum"]);
        Assert.Equal(3, values["Ingredient effects known"]);
        Assert.Equal(2, values["Books read (records)"]);
        Assert.Equal(30, values["Alchemy"]);
        Assert.Equal(3, values["Stat A"]);
    }

    [Fact]
    public void A_statistic_named_like_an_earlier_value_is_left_out()
    {
        var (values, statistics) = TimelineValues.From(Chosen());

        Assert.Equal(12, values["Level"]); // the header's level, not the statistic's 99
        Assert.Equal(30, values["Alchemy"]); // the skill, not the statistic's 5
        Assert.Equal(["Stat A", "Stat B"], statistics.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Without_the_player_s_layout_there_are_no_attributes_or_skills()
    {
        var (values, statistics) = TimelineValues.From(Chosen() with { Player = null, PlayerStateError = "did not fit" });

        Assert.Equal(["Level", "Gold carried", "Ingredient effects known", "Books read (records)", "Stat A", "Alchemy", "Stat B"], values.Keys);
        Assert.Equal(5, values["Alchemy"]); // now the statistic, since no skill took the name
        Assert.Contains("Alchemy", statistics);
    }

    [Fact]
    public void No_gold_and_no_ingredients_give_0()
    {
        var (values, _) = TimelineValues.From(Chosen() with { Inventory = [], IngredientsKnown = [], BooksRead = [] });

        Assert.Equal(0, values["Gold carried"]);
        Assert.Equal(0, values["Ingredient effects known"]);
        Assert.Equal(0, values["Books read (records)"]);
    }
}

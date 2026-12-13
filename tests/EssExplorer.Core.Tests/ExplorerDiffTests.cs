using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>Two explorer records compared: Save 7 against copies of itself with chosen fields changed.</summary>
public class ExplorerDiffTests
{
    private static readonly Lazy<ExplorerRecord> Save7 = new(() =>
        new ExplorerData().Read(Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single()));

    private static ExplorerRecord Saved => Save7.Value;

    private static QuestState Quest(string id, string state, long? stage) =>
        new(id, $"Quest {id}", "0000", state, [], stage, 0, []);

    [Fact]
    public void A_save_compared_with_itself_has_no_changes()
    {
        var diff = ExplorerDiff.Compare(Saved, Saved);

        Assert.Null(diff.Level);
        Assert.Equal(PlayerStateMissing.None, diff.PlayerStateMissing);
        Assert.Empty(diff.Skills);
        Assert.Empty(diff.NewPerks);
        Assert.Empty(diff.NewSpells);
        Assert.Empty(diff.Stats);
        Assert.Empty(diff.LocationsCleared);
        Assert.Empty(diff.BooksRead);
        Assert.Empty(diff.Quests);
        Assert.Empty(diff.IngredientsLearned);
        Assert.Empty(diff.Inventory);
    }

    [Fact]
    public void Character_perks_spells_statistics_places_and_books_that_changed_are_listed()
    {
        var player = Saved.Player!;
        var alchemy = player.SkillsBase["Alchemy"];
        var stat = Saved.Stats.Keys.First();
        var now = Saved with
        {
            Header = Saved.Header with { Level = Saved.Header.Level + 1 },
            Player = player with
            {
                SkillsBase = new Dictionary<string, long>(player.SkillsBase) { ["Alchemy"] = alchemy + 2, ["Not Before"] = 5 },
                Perks = [.. player.Perks, "Perk A"],
                Spells = [.. player.Spells, "Spell A"],
            },
            Stats = new Dictionary<string, long>(Saved.Stats) { [stat] = Saved.Stats[stat] + 3, ["New Stat"] = 1 },
            LocationsCleared = [.. Saved.LocationsCleared, "Place A"],
            BooksRead = [.. Saved.BooksRead, new BookRead("00000B01", "Book A", SkillBook: true)],
        };
        var before = Saved with { Stats = new Dictionary<string, long>(Saved.Stats) { ["Gone Stat"] = 4 } };

        var diff = ExplorerDiff.Compare(now, before);

        Assert.Equal(new Change<long>("Level", Saved.Header.Level, Saved.Header.Level + 1), diff.Level);
        Assert.Equal([new Change<long>("Alchemy", alchemy, alchemy + 2)], diff.Skills); // a skill only one save holds is left out
        Assert.Equal(["Perk A"], diff.NewPerks);
        Assert.Equal(["Spell A"], diff.NewSpells);
        Assert.Equal([new CountChange(stat, 3), new CountChange("New Stat", 1), new CountChange("Gone Stat", -4)], diff.Stats);
        Assert.Equal(["Place A"], diff.LocationsCleared);
        Assert.Equal("Book A", Assert.Single(diff.BooksRead).Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Perks_spells_and_skills_are_not_compared_when_either_player_state_is_missing(bool currentMissing)
    {
        var without = Saved with { Player = null, PlayerStateError = "process head kind 0" };
        var diff = currentMissing ? ExplorerDiff.Compare(without, Saved) : ExplorerDiff.Compare(Saved, without);

        Assert.Equal(currentMissing ? PlayerStateMissing.Current : PlayerStateMissing.Previous, diff.PlayerStateMissing);
        Assert.Empty(diff.NewPerks); // not every perk listed as new
        Assert.Empty(diff.NewSpells);
        Assert.Empty(diff.Skills);
    }

    [Fact]
    public void Quests_that_started_or_changed_state_or_stage_are_listed()
    {
        var before = Saved with
        {
            Quests = [Quest("A", "running", 10), Quest("B", "running", 10), Quest("C", "running", 10), Quest("D", "running", null)],
        };
        var now = Saved with
        {
            Quests =
            [
                Quest("A", "completed", 200), // state changed
                Quest("B", "running", 20), // stage changed
                Quest("C", "running", 10), // unchanged
                Quest("D", "running", 5), // first stage
                Quest("E", "running", 10), // new, with a stage
                Quest("F", "running", null), // new, no stage yet: not started
            ],
        };

        var diff = ExplorerDiff.Compare(now, before);

        Assert.Equal(
            [
                new QuestChange("A", "Quest A", "running", "completed", 10, 200),
                new QuestChange("B", "Quest B", "running", "running", 10, 20),
                new QuestChange("D", "Quest D", "running", "running", null, 5),
                new QuestChange("E", "Quest E", null, "running", null, 10),
            ],
            diff.Quests);
        Assert.True(diff.Quests[3].Started);
        Assert.False(diff.Quests[0].Started);
    }

    [Fact]
    public void A_form_listed_twice_in_the_earlier_save_is_compared_by_its_first_entry()
    {
        var before = Saved with { Quests = [Quest("A", "running", 10), Quest("A", "completed", 99)] };
        var now = Saved with { Quests = [Quest("A", "running", 20)] };

        Assert.Equal([new QuestChange("A", "Quest A", "running", "running", 10, 20)], ExplorerDiff.Compare(now, before).Quests);
    }

    [Fact]
    public void Ingredient_effects_known_only_in_the_later_save_are_learned()
    {
        var effects = new IngredientEffectState[] { new("Effect 1", true), new("Effect 2", true), new("Effect 3", false), new("Effect 4", true) };
        var before = Saved with { IngredientsKnown = [new KnownIngredient("0001", "Ingredient A", 0b0001, effects)] };
        var now = Saved with
        {
            IngredientsKnown =
            [
                new KnownIngredient("0001", "Ingredient A", 0b1011, effects),
                new KnownIngredient("0002", "Ingredient B", 0b0001, [new("Effect X", true)]), // not in the earlier save
            ],
        };

        var diff = ExplorerDiff.Compare(now, before);

        Assert.Equal(2, diff.IngredientsLearned.Count);
        Assert.Equal(["Effect 2", "Effect 4"], diff.IngredientsLearned[0].Effects);
        Assert.Equal(["Effect X"], diff.IngredientsLearned[1].Effects);
    }

    [Fact]
    public void Inventory_counts_are_compared_by_form_ID_across_stacks()
    {
        var before = Saved with
        {
            Inventory =
            [
                new InventoryItem("Item A", "00000A01", 100),
                new InventoryItem("Item B", "00000A02", 1),
                new InventoryItem("Item B", "00000A02", 1, Worn: true), // a second stack of the same item
                new InventoryItem("Item C", "00000A03", 2),
                new InventoryItem("Item D", "00000A04", 0), // a count of 0 holds nothing
                new InventoryItem("Same Name", "00000A05", 1),
            ],
        };
        var now = Saved with
        {
            Inventory =
            [
                new InventoryItem("Item A", "00000A01", 60),
                new InventoryItem("Item B", "00000A02", 2),
                new InventoryItem("Item E", "00000A06", 3),
                new InventoryItem("Same Name", "01000A05", 1), // another form with the same name
            ],
        };

        var diff = ExplorerDiff.Compare(now, before);

        Assert.Equal(
            [
                new ItemChange("00000A01", "Item A", -40),
                new ItemChange("00000A03", "Item C", -2),
                new ItemChange("00000A05", "Same Name", -1),
                new ItemChange("00000A06", "Item E", 3),
                new ItemChange("01000A05", "Same Name", 1),
            ],
            diff.Inventory.OrderBy(c => c.Id, StringComparer.Ordinal));
    }
}

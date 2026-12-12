using EssExplorer.Core.Explorer;
using Record = EssExplorer.Core.Decoding.Record;

namespace EssExplorer.Core.Tests;

/// <summary>Perks, spells and favourites the app's own tables do not know are named by the names source (the game's plugins in the app).</summary>
public class ExplorerNamesTests
{
    private sealed class Names(Dictionary<uint, string> names) : IFormNames
    {
        public string? Name(uint formId) => names.GetValueOrDefault(formId);
    }

    [Fact]
    public void Light_plugin_perks_and_spells_take_their_names_from_the_names_source()
    {
        // Save 7 holds perk FE00484F and spell FE00085B (light plugins), which nothing else names.
        var save = Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single();
        var plugins = new Names(new() { [0xFE00484F] = "Plugin Perk", [0xFE00085B] = "Plugin Spell" });

        var without = new ExplorerData().Build(save);
        var with = new ExplorerData(plugins).Build(save);

        static List<string> Strings(Record r, string key) => [.. ((List<object?>)r[key]!).Cast<string>()];
        Assert.Contains("FE00484F", Strings(without, "perks"));
        Assert.Contains("Plugin Perk", Strings(with, "perks"));
        Assert.DoesNotContain("FE00484F", Strings(with, "perks"));
        Assert.Contains("Plugin Spell", Strings(with, "spells"));
        Assert.Contains("Plugin Spell", Strings(with, "favourites"));
        Assert.Contains("Mage Stone (stone perk)", Strings(with, "perks")); // the app's own labels still come first
    }

    [Fact]
    public void A_cleared_location_named_for_a_word_wall_lists_its_shout()
    {
        // Word walls come from the cleared locations' names (heuristic), so a save shows them only with
        // names. UESP (Skyrim:Angarvunde) puts a word of Animal Allegiance there.
        var save = Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single();
        var cleared = new ExplorerData().Read(save).LocationsClearedIds;
        Assert.NotEmpty(cleared);
        var names = new Names(new() { [Convert.ToUInt32(cleared[0], 16)] = "Angarvunde" });

        var record = new ExplorerData(names).Read(save);

        Assert.Equal([new WordWall("Angarvunde", "Animal Allegiance")], record.WordWallsInferred);
        Assert.Empty(new ExplorerData().Read(save).WordWallsInferred);
    }

    private sealed class Items(Dictionary<uint, ItemInfo> items) : IItemInfo
    {
        public ItemInfo? Item(uint formId) => items.TryGetValue(formId, out var i) ? i : null;
    }

    [Fact]
    public void Layered_sources_answer_from_the_first_that_knows()
    {
        var names = new LayeredFormNames(new Names(new() { [1] = "First" }), new Names(new() { [1] = "Second", [2] = "Only second" }));
        Assert.Equal("First", names.Name(1));
        Assert.Equal("Only second", names.Name(2));
        Assert.Null(names.Name(3));

        var sword = new ItemInfo(ItemGroup.Weapons, 25, 9);
        var items = new LayeredItemInfo(NoGameData.Instance, new Items(new() { [1] = sword }));
        Assert.Equal(sword, items.Item(1));
        Assert.Null(items.Item(2));
    }
}

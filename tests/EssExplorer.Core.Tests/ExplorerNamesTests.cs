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
}

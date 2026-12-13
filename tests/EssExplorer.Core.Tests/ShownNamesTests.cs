using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>What a shown name says about its record: no name, or a quest a player would recognise (heuristic).</summary>
public class ShownNamesTests
{
    [Theory]
    [InlineData("ModPerk (editor ID)", true)]
    [InlineData("ModPerk (editor ID) r2", true)] // a ranked perk shown by its editor ID
    [InlineData("0A000D62", true)]
    [InlineData("0401CAEA r2", true)] // a ranked perk with no name
    [InlineData("0a000d62", false)] // form IDs are shown in upper case
    [InlineData("0A000D6", false)]
    [InlineData("Player-made potion: Effect A 20, ModEffect (editor ID)", false)] // a label, not an unnamed record
    [InlineData("Perk A r2", false)]
    [InlineData("Item A", false)]
    public void Entries_without_a_name_are_recognised(string shown, bool unnamed) =>
        Assert.Equal(unnamed, ShownNames.HasNoName(shown));

    [Theory]
    [InlineData("The Lost Ring", true)]
    [InlineData("A Quest", true)]
    [InlineData("LostRing", false)] // no space: an internal name
    [InlineData("LostRingQuest (editor ID)", false)]
    [InlineData("dun Lost Ring", false)] // internal prefixes
    [InlineData("DLC1 Lost Ring", false)]
    [InlineData("MS05 Lost Ring", false)]
    [InlineData("Dialogue Lost Ring", false)]
    [InlineData("Freeform Lost Ring", false)]
    [InlineData("MS Lost Ring", true)] // MS without a digit is not the prefix
    public void Player_facing_quests_are_told_from_internal_ones(string name, bool playerFacing) =>
        Assert.Equal(playerFacing, ShownNames.IsPlayerFacingQuest(name));
}

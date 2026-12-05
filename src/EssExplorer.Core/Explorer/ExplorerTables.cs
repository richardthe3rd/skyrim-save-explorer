namespace EssExplorer.Core.Explorer;

/// <summary>
/// Lookup tables carried over from tools/explorer_data.py (the reference explorer). Generated from
/// that file; edit there and regenerate, or edit both.
/// </summary>
internal static class ExplorerTables
{
    /// <summary>Perk names the explorer shows in place of IDs.</summary>
    public static readonly IReadOnlyDictionary<uint, string> Perks = new Dictionary<uint, string>
    {
        [0x000F2CA6] = "Novice Alteration",
        [0x000F2CA7] = "Novice Conjuration",
        [0x000F2CA8] = "Novice Destruction",
        [0x000F2CAA] = "Novice Restoration",
        [0x000C44B7] = "Apprentice Alteration",
        [0x000C44BF] = "Apprentice Destruction",
        [0x000C44C0] = "Adept Destruction",
        [0x000581E7] = "Augmented Flames 1",
        [0x0010FCF8] = "Augmented Flames 2",
        [0x000581EA] = "Augmented Frost 1",
        [0x0010FCF9] = "Augmented Frost 2",
        [0x00058200] = "Augmented Shock 1",
        [0x000153CF] = "Destruction Dual Casting",
        [0x000640B3] = "Mystic Binding",
        [0x000153D2] = "Impact",
        [0x0010D969] = "Well Rested (hidden)",
        [0x00053128] = "Magic Resistance 1",
        [0x000D7999] = "Mage Armor 1",
        [0x000D799A] = "Mage Armor 2",
        [0x000D799B] = "Mage Armor 3",
        [0x000BEE97] = "Enchanter 1",
        [0x000C367C] = "Enchanter 2",
        [0x000C367D] = "Enchanter 3",
        [0x000581F4] = "Recovery 1",
        [0x000581F5] = "Recovery 2",
        [0x000E5F49] = "Mage Stone (stone perk)",
        [0x0006BC37] = "MGEnthirVendorPerk (hidden)",
    };

    /// <summary>Spell names the explorer shows in place of IDs.</summary>
    public static readonly IReadOnlyDictionary<uint, string> Spells = new Dictionary<uint, string>
    {
        [0x00012FCD] = "Flames",
        [0x00012FCC] = "Healing",
        [0x00012FD0] = "Firebolt",
        [0x0001C789] = "Fireball",
        [0x0002B96B] = "Frostbite",
        [0x0002B96C] = "Ice Spike",
        [0x0002DD2A] = "Sparks",
        [0x0002DD29] = "Lightning Bolt",
        [0x0005DB90] = "Fire Rune",
        [0x000204C3] = "Conjure Flame Atronach",
        [0x000640B6] = "Conjure Familiar",
        [0x000211EB] = "Bound Sword",
        [0x0007E8E1] = "Raise Zombie",
        [0x0005AD5C] = "Oakflesh",
        [0x0005AD5D] = "Stoneflesh",
        [0x00043324] = "Candlelight",
        [0x000211EE] = "Detect Life",
        [0x0004DEE8] = "Courage",
        [0x00021143] = "Clairvoyance",
        [0x00013018] = "Lesser Ward",
        [0x000AA022] = "Dragonskin",
        [0x000E5F47] = "Mage Stone (ability)",
    };

    /// <summary>Crime factions to hold names.</summary>
    public static readonly IReadOnlyDictionary<uint, string> Crime = new Dictionary<uint, string>
    {
        [0x000267E3] = "Eastmarch",
        [0x000267EA] = "Whiterun",
        [0x0002816B] = "The Rift",
        [0x0002816C] = "The Reach",
        [0x0002816D] = "Hjaalmarch",
        [0x0002816E] = "The Pale",
        [0x0002816F] = "Winterhold",
        [0x00028170] = "Falkreath",
        [0x00029DB0] = "Haafingar",
        [0x00028848] = "Imperial",
        [0x00028849] = "Stormcloak",
        [0x00028713] = "Orcs",
        [0x0010B1FC] = "Cidhna Mine",
    };

    /// <summary>Faction names (recalled, not checked against a source).</summary>
    public static readonly IReadOnlyDictionary<uint, string> Factions = new Dictionary<uint, string>
    {
        [0x00000DB1] = "PlayerFaction (recalled)",
        [0x0001F259] = "College of Winterhold (recalled)",
    };

    /// <summary>The 18 skills, in ActorValue order (indices 6-23).</summary>
    public static readonly IReadOnlyList<string> Skills = ["One-Handed", "Two-Handed", "Archery", "Block", "Smithing", "Heavy Armor", "Light Armor", "Pickpocket", "Lockpicking", "Sneak", "Alchemy", "Speech", "Alteration", "Conjuration", "Destruction", "Illusion", "Restoration", "Enchanting"];

    public static readonly IReadOnlyList<string> Months = ["Morning Star", "Sun's Dawn", "First Seed", "Rain's Hand", "Second Seed", "Midyear", "Sun's Height", "Last Seed", "Hearthfire", "Frostfall", "Sun's Dusk", "Evening Star"];

    /// <summary>ActorValue index to attribute name.</summary>
    public static readonly IReadOnlyList<(int Index, string Name)> AttributeAvs = [(24, "Health"), (25, "Magicka"), (26, "Stamina"), (27, "HealRate"), (28, "MagickaRate"), (29, "StaminaRate"), (32, "CarryWeight")];

    /// <summary>Word wall locations per shout, from UESP Skyrim:Word_Wall (fetched 25 Nov 2026).</summary>
    public static readonly IReadOnlyDictionary<string, string> WordWalls = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ancient's Ascent"] = "Animal Allegiance",
        ["Angarvunde"] = "Animal Allegiance",
        ["Ysgramor's Tomb"] = "Animal Allegiance",
        ["Northwind Summit"] = "Aura Whisper",
        ["Valthume"] = "Aura Whisper",
        ["Volunruud"] = "Aura Whisper",
        ["Vahlok's Tomb"] = "Battle Fury",
        ["Ironbind Barrow"] = "Become Ethereal",
        ["Lost Valley Redoubt"] = "Become Ethereal",
        ["Ustengrav"] = "Become Ethereal",
        ["Saering's Watch"] = "Bend Will",
        ["Benkongerike"] = "Cyclone",
        ["Kolbjorn Barrow"] = "Cyclone",
        ["White Ridge Sanctum"] = "Cyclone",
        ["Eldersblood Peak"] = "Disarm",
        ["Silverdrift Lair"] = "Disarm",
        ["Snow Veil Sanctum"] = "Disarm",
        ["Dead Crone Rock"] = "Dismay",
        ["Lost Tongue Overlook"] = "Dismay",
        ["Shalidor's Maze"] = "Dismay",
        ["Raven Rock Mine"] = "Dragon Aspect",
        ["Temple of Miraak"] = "Dragon Aspect",
        ["Arcwind Point"] = "Drain Vitality",
        ["Dimhollow Crypt"] = "Drain Vitality",
        ["Forgotten Vale"] = "Drain Vitality",
        ["Dragontooth Crater"] = "Elemental Fury",
        ["Shriekwind Bastion"] = "Elemental Fury",
        ["Dustman's Cairn"] = "Fire Breath",
        ["Sunderstone Gorge"] = "Fire Breath",
        ["Throat of the World"] = "Fire Breath",
        ["Bonestrewn Crest"] = "Frost Breath",
        ["Folgunthur"] = "Frost Breath",
        ["Skyborn Altar"] = "Frost Breath",
        ["Frostmere Crypt"] = "Ice Form",
        ["Mount Anthor"] = "Ice Form",
        ["Saarthal"] = "Ice Form",
        ["Ragnvald"] = "Kyne's Peace",
        ["Rannveig's Fast"] = "Kyne's Peace",
        ["Shroud Hearth Barrow"] = "Kyne's Peace",
        ["Autumnwatch Tower"] = "Marked for Death",
        ["Forsaken Cave"] = "Marked for Death",
        ["Hag's End"] = "Slow Time",
        ["Korvanjund"] = "Slow Time",
        ["Labyrinthian"] = "Slow Time",
        ["Forelhost"] = "Storm Call",
        ["High Gate Ruins"] = "Storm Call",
        ["Skuldafn"] = "Storm Call",
        ["Shearpoint"] = "Throw Voice",
        ["Bleak Falls Barrow"] = "Unrelenting Force",
        ["Dead Men's Respite"] = "Whirlwind Sprint",
        ["Volskygge"] = "Whirlwind Sprint",
    };
}

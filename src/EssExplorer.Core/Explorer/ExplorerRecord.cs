using System.Globalization;
using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.Explorer;

/// <summary>
/// The explorer's view of one save, typed. <see cref="ToRecord"/> gives the same keys and values as
/// tools/python/explorer_data.py, which <c>RegressionTests</c> compare with the reference. Names in
/// keys ending <c>_inferred</c> or <c>_derived</c> there are marked <c>Inferred</c> or <c>Derived</c> here.
/// Dictionaries keep the order the record was built in.
/// </summary>
public sealed record ExplorerRecord
{
    public required ExplorerHeader Header { get; init; }

    public required IReadOnlyList<string> Plugins { get; init; }

    /// <summary>Light (ESL) plugins.</summary>
    public required IReadOnlyList<string> Light { get; init; }

    /// <summary>Statistics with a non-zero value, by the game's stat name.</summary>
    public required IReadOnlyDictionary<string, long> Stats { get; init; }

    /// <summary>The category of each stat in <see cref="Stats"/>, as the save stores it. UESP (Misc Stats):
    /// 0 General, 1 Quest, 2 Combat, 3 Magic, 4 Crafting, 5 Crime, 6 DLC (not shown in the game's menu).</summary>
    public required IReadOnlyDictionary<string, long> StatCategories { get; init; }

    /// <summary>The player's perks, spells, skills and attributes (inferred layout); null when that part
    /// of the save did not fit it, and <see cref="PlayerStateError"/> says why.</summary>
    public PlayerState? Player { get; init; }

    public string? PlayerStateError { get; init; }

    /// <summary>Heuristic: found by scanning the player's ACHR body.</summary>
    public required IReadOnlyList<ActiveEffect> ActiveEffects { get; init; }

    /// <summary>Survival Mode needs (fatigue, hunger, cold) that the save holds; identified from values across saves (inferred).</summary>
    public required IReadOnlyDictionary<string, double> SurvivalNeedsInferred { get; init; }

    public required IReadOnlyList<string> Favourites { get; init; }

    public required IReadOnlyList<InventoryItem> Inventory { get; init; }

    /// <summary>Actors holding the follower quest, by form ID (8 hex digits), with their inventory when the save stores one.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<InventoryItem>?> FollowerQuestActors { get; init; }

    /// <summary>Player-made items by kind (weaponEnch, armourEnch, potion, poison); kinds with none are left out.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<PlayerMadeItem>> PlayerMade { get; init; }

    public required Position Position { get; init; }

    /// <summary>Null when the save holds no game-year global.</summary>
    public GameTime? GameTime { get; init; }

    public required IReadOnlyList<CrimeCounters> CrimeInferred { get; init; }

    public required IReadOnlyList<KnownIngredient> IngredientsKnown { get; init; }

    public required IReadOnlyList<BookRead> BooksRead { get; init; }

    public required IReadOnlyList<string> LocationsCleared { get; init; }

    /// <summary>The form IDs (8 hex digits) of <see cref="LocationsCleared"/>, in the same order.</summary>
    public required IReadOnlyList<string> LocationsClearedIds { get; init; }

    public required IReadOnlyList<WordWall> WordWallsInferred { get; init; }

    public required IReadOnlyList<WordOfPower> WordsOfPower { get; init; }

    public required IReadOnlyList<QuestState> Quests { get; init; }

    public required IReadOnlyList<string> EnchantmentsKnownInferred { get; init; }

    public required IReadOnlyList<FactionRank> FactionsInferred { get; init; }

    public required IReadOnlyList<MapMarkerState> MapMarkersInferred { get; init; }

    /// <summary>Dragon souls collected less words of power unlocked (derived).</summary>
    public required long DragonSoulsUnspentDerived { get; init; }

    /// <summary>The record in the Python reference's shape (keys, order and value types).</summary>
    public Record ToRecord()
    {
        var r = new Record
        {
            ["header"] = Header.ToRecord(),
            ["plugins"] = Strings(Plugins),
            ["light"] = Strings(Light),
            ["stats"] = Map(Stats, v => v),
            ["stat_categories"] = Map(StatCategories, v => v),
        };
        if (Player is { } p)
        {
            r["perks"] = Strings(p.Perks);
            r["spells"] = Strings(p.Spells);
            r["skills"] = new List<object?> { Map(p.SkillsCurrent, v => v), Map(p.SkillsMaximum, v => v) };
            r["attributes"] = new Record
            {
                ["current"] = Map(p.AttributesCurrent, v => v),
                ["maximum"] = Map(p.AttributesMaximum, v => v),
                ["base"] = Map(p.AttributesBase, v => v),
            };
            r["skills_base"] = Map(p.SkillsBase, v => v);
        }
        else
        {
            r["player_state_error"] = PlayerStateError;
        }

        r["active_effects"] = Rows(ActiveEffects, e => e.ToRecord());
        r["survival_needs_inferred"] = Map(SurvivalNeedsInferred, v => v);
        r["favourites"] = Strings(Favourites);
        r["inventory"] = Rows(Inventory, i => i.ToRecord());
        r["follower_quest_actors"] = Map(FollowerQuestActors, v => v is null ? null : Rows(v, i => i.ToRecord()));
        r["player_made"] = Map(PlayerMade, v => Rows(v, i => i.ToRecord()));
        r["position"] = Position.ToRecord();
        if (GameTime is { } g)
        {
            r["game_time"] = g.ToRecord();
        }

        r["crime_inferred"] = Rows(CrimeInferred, c => c.ToRecord());
        r["ingredients_known"] = Rows(IngredientsKnown, i => i.ToRecord());
        r["books_read"] = Rows(BooksRead, b => b.ToRecord());
        r["locations_cleared"] = Strings(LocationsCleared);
        r["locations_cleared_ids"] = Strings(LocationsClearedIds);
        r["word_walls_inferred"] = Rows(WordWallsInferred, w => w.ToRecord());
        r["words_of_power"] = Rows(WordsOfPower, w => w.ToRecord());
        r["quests"] = Rows(Quests, q => q.ToRecord());
        r["enchantments_known_inferred"] = Strings(EnchantmentsKnownInferred);
        r["factions_inferred"] = Rows(FactionsInferred, f => f.ToRecord());
        r["map_markers_inferred"] = Rows(MapMarkersInferred, m => m.ToRecord());
        r["dragon_souls_unspent_derived"] = DragonSoulsUnspentDerived;
        return r;
    }

    internal static List<object?> Strings(IEnumerable<string> values) => [.. values];

    internal static List<object?> Longs(IEnumerable<long> values) => [.. values.Select(v => (object?)v)];

    internal static List<object?> Rows<T>(IEnumerable<T> rows, Func<T, Record> convert) => [.. rows.Select(r => (object?)convert(r))];

    internal static Record Map<T>(IReadOnlyDictionary<string, T> values, Func<T, object?> convert)
    {
        var r = new Record();
        foreach (var (k, v) in values)
        {
            r[k] = convert(v);
        }

        return r;
    }
}

public sealed record ExplorerHeader(
    long Version,
    long SaveNumber,
    string Name,
    long Level,
    string Location,
    string Playtime,
    string Race,
    long Sex,
    double Xp,
    double XpNeeded,
    string SavedUtc,
    long ScreenshotWidth,
    long ScreenshotHeight)
{
    /// <summary>The time played (<see cref="Playtime"/>); null when it is not in the "hhh.mm.ss" form.</summary>
    public TimeSpan? Played => PlayTime.Parse(Playtime);

    internal Record ToRecord() => new()
    {
        ["version"] = Version,
        ["saveNumber"] = SaveNumber,
        ["name"] = Name,
        ["level"] = Level,
        ["location"] = Location,
        ["playtime"] = Playtime,
        ["race"] = Race,
        ["sex"] = Sex,
        ["xp"] = Xp,
        ["xpNeeded"] = XpNeeded,
        ["savedUTC"] = SavedUtc,
        ["screenshot_size"] = new List<object?> { ScreenshotWidth, ScreenshotHeight },
    };
}

/// <summary>The player state read with the inferred layout. Skills and attributes are keyed by name.</summary>
/// <param name="Perks">Perk names, with " rN" for ranks above 1.</param>
/// <param name="Spells">Spell names, sorted, without repeats.</param>
/// <param name="SkillsCurrent">From the first actor-value table of the process head.</param>
/// <param name="SkillsMaximum">From the second actor-value table of the process head.</param>
/// <param name="AttributesCurrent">Health, Magicka and Stamina from the first table.</param>
/// <param name="AttributesMaximum">Health, Magicka and Stamina from the second table.</param>
/// <param name="AttributesBase">Base actor values: the attributes, heal rate and carry weight.</param>
/// <param name="SkillsBase">Base skill levels.</param>
public sealed record PlayerState(
    IReadOnlyList<string> Perks,
    IReadOnlyList<string> Spells,
    IReadOnlyDictionary<string, long> SkillsCurrent,
    IReadOnlyDictionary<string, long> SkillsMaximum,
    IReadOnlyDictionary<string, double> AttributesCurrent,
    IReadOnlyDictionary<string, double> AttributesMaximum,
    IReadOnlyDictionary<string, double> AttributesBase,
    IReadOnlyDictionary<string, long> SkillsBase);

/// <summary>Heuristic: an active effect found by a byte-pattern scan; <see cref="Flags"/> as 8 hex digits.</summary>
public sealed record ActiveEffect(string Spell, long EffectIndex, double Magnitude, bool Active, string Flags, string? Source)
{
    internal Record ToRecord() => new()
    {
        ["spell"] = Spell,
        ["effect_index"] = EffectIndex,
        ["magnitude"] = Magnitude,
        ["active"] = Active,
        ["flags"] = Flags,
        ["source"] = Source,
    };
}

/// <summary>An inventory entry; <see cref="Id"/> is 8 hex digits and owner fields are null without an owner.</summary>
public sealed record InventoryItem(string Item, string Id, long Count, bool Worn = false, string? Owner = null, string? OwnerName = null)
{
    internal Record ToRecord()
    {
        var r = new Record { ["item"] = Item, ["id"] = Id, ["count"] = Count };
        if (Worn)
        {
            r["worn"] = true;
        }

        if (Owner is not null)
        {
            r["owner"] = Owner;
            r["owner_name"] = OwnerName;
        }

        return r;
    }
}

/// <summary>A player-made enchantment, potion or poison: each effect as "name mag M dur Ns".</summary>
public sealed record PlayerMadeItem(string Id, IReadOnlyList<MadeEffect> Effects)
{
    internal Record ToRecord() => new() { ["id"] = Id, ["effects"] = ExplorerRecord.Strings(Effects.Select(e => e.ExplorerValue)) };
}

/// <summary>One effect of a player-made potion, poison or enchantment: its name, magnitude and duration in seconds.</summary>
public sealed record MadeEffect(string Name, double Magnitude, long Duration)
{
    /// <summary>The explorer record's form, as the Python reference writes it: "Resist Fire mag 13 dur 60s".</summary>
    public string ExplorerValue => string.Create(CultureInfo.InvariantCulture, $"{Name} mag {Py.G(Magnitude)} dur {Duration}s");
}

public sealed record Position(string Worldspace, string WorldspaceName, string Cell, bool Outdoors, long CellX, long CellY, long X, long Y, long Z)
{
    internal Record ToRecord() => new()
    {
        ["worldspace"] = Worldspace,
        ["worldspace_name"] = WorldspaceName,
        ["cell"] = Cell,
        ["outdoors"] = Outdoors,
        ["cell_xy"] = new List<object?> { CellX, CellY },
        ["xyz"] = new List<object?> { X, Y, Z },
    };
}

/// <summary>The in-game date. <see cref="MonthIndex"/> counts from 0 (Morning Star).</summary>
public sealed record GameTime(string Year, long MonthIndex, long Day, string Time, double DaysPassed)
{
    /// <summary>The month's name, or its number when it is out of range.</summary>
    public string Month => MonthIndex is >= 0 and < 12
        ? ExplorerTables.Months[(int)MonthIndex]
        : MonthIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal Record ToRecord() => new()
    {
        ["year"] = Year,
        ["month"] = MonthIndex is >= 0 and < 12 ? Month : MonthIndex,
        ["day"] = Day,
        ["time"] = Time,
        ["days_passed"] = DaysPassed,
    };
}

/// <summary>Heuristic: a hold's crime faction and two counters whose meaning is not confirmed.</summary>
public sealed record CrimeCounters(string Hold, string Faction, long CounterA, long CounterB)
{
    internal Record ToRecord() => new() { ["hold"] = Hold, ["faction"] = Faction, ["counter_a"] = CounterA, ["counter_b"] = CounterB };
}

/// <summary>Heuristic: an ingredient with its known-effects bitmask (bit 0 = first effect).</summary>
public sealed record KnownIngredient(string Id, string Name, long Mask, IReadOnlyList<IngredientEffectState> Effects)
{
    internal Record ToRecord() => new()
    {
        ["id"] = Id,
        ["name"] = Name,
        ["mask"] = Mask,
        ["effects"] = ExplorerRecord.Rows(Effects, e => new Record { ["name"] = e.Name, ["known"] = e.Known }),
    };
}

public sealed record IngredientEffectState(string Name, bool Known);

public sealed record BookRead(string Id, string Name, bool SkillBook)
{
    internal Record ToRecord() => new() { ["id"] = Id, ["name"] = Name, ["skill_book"] = SkillBook };
}

/// <summary>Inferred: a word wall at a cleared location and the shout it teaches.</summary>
public sealed record WordWall(string Location, string Shout)
{
    internal Record ToRecord() => new() { ["location"] = Location, ["shout"] = Shout };
}

/// <summary>Heuristic: <see cref="UnlockedInferred"/> reads byte 2 of the WOOP body.</summary>
public sealed record WordOfPower(string Id, string Name, bool UnlockedInferred)
{
    internal Record ToRecord() => new() { ["id"] = Id, ["name"] = Name, ["unlocked_inferred"] = UnlockedInferred };
}

/// <summary>
/// A quest the save records. <see cref="Flags"/> is 4 hex digits; <see cref="State"/> is completed,
/// failed, running or stopped; <see cref="StageMax"/> is the highest done stage, null when none is.
/// </summary>
public sealed record QuestState(
    string Id,
    string Name,
    string Flags,
    string State,
    IReadOnlyList<long> StagesDone,
    long? StageMax,
    long StagesKnown,
    IReadOnlyList<QuestObjectiveState> ObjectivesInferred)
{
    internal Record ToRecord() => new()
    {
        ["id"] = Id,
        ["name"] = Name,
        ["flags"] = Flags,
        ["state"] = State,
        ["stages_done"] = ExplorerRecord.Longs(StagesDone),
        ["stage_max"] = StageMax,
        ["stages_known"] = StagesKnown,
        ["objectives_inferred"] = ExplorerRecord.Rows(ObjectivesInferred, o => new Record { ["index"] = o.Index, ["state"] = o.State }),
    };
}

/// <summary>Inferred: an objective's index (the quest's QOBJ number) and state (1 to 4 in the test saves).</summary>
public sealed record QuestObjectiveState(long Index, long State);

public sealed record FactionRank(string Id, string Name, long Rank)
{
    internal Record ToRecord() => new() { ["id"] = Id, ["name"] = Name, ["rank"] = Rank };
}

/// <summary>
/// A map marker the save records. <see cref="Flag"/> is the marker's stored flag; <see cref="Position"/>
/// is its rounded world position, given only for markers in Tamriel.
/// </summary>
public sealed record MapMarkerState(string Id, string Name, long Flag, IReadOnlyList<long>? Position)
{
    internal Record ToRecord()
    {
        var r = new Record { ["id"] = Id, ["name"] = Name, ["flag"] = Flag };
        if (Position is not null)
        {
            r["pos"] = ExplorerRecord.Longs(Position);
        }

        return r;
    }
}

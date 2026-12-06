using System.Buffers.Binary;
using System.Globalization;
using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Decoding.ChangeFlags;

namespace EssExplorer.Core.Explorer;

/// <summary>
/// The explorer's view of one save: a port of tools/explorer_data.py, producing the same record
/// (same keys, same values) so the two can be checked against each other.
/// </summary>
/// <remarks>
/// Where the data comes from:
/// <list type="bullet">
/// <item><b>documented</b>: decoded from a UESP layout (header, stats, position, game time, survival
/// globals, favourites, player-made items, inventories, factions, quests, books, cleared locations,
/// map markers, enchantments).</item>
/// <item><b>inferred</b>: the decoder's labelled inferred layouts (perks, spells, skills, attributes).</item>
/// <item><b>heuristic</b>: read here from change-form bodies the decoder keeps as raw bytes, using
/// layouts worked out from this playthrough's saves (active effects, crime counters, known
/// ingredient effects, words of power).</item>
/// </list>
/// Differences from the Python: a save whose player state does not fit the inferred layout still
/// produces a record (without perks, spells, skills and attributes; "player_state_error" says why),
/// and the screenshot is returned as RGBA pixels rather than a base64 PNG.
/// </remarks>
public sealed class ExplorerData
{
    private const uint GameYear = 0x35;
    private const uint GameMonth = 0x36;
    private const uint GameDay = 0x37;
    private const uint GameHour = 0x38;
    private const uint GameDaysPassed = 0x39;
    private const uint FollowerQuest = 0x000750BA; // DialogueFollower
    private const uint Tamriel = 0x0000003C;
    private const long ExtraWorn = 22;
    private const long ExtraWornLeft = 23;
    private const long ExtraOwnership = 33;
    private const long ExtraMapMarker = 44;

    // Survival Mode needs; identified from values across saves (inferred).
    private static readonly (string Name, uint Id)[] SurvivalNeeds =
        [("fatigue", 0xFE001816), ("hunger", 0xFE00181A), ("cold", 0xFE00181B)];

    private static readonly HashSet<string> DecodedTypes = new(["QUST"], StringComparer.Ordinal);

    private readonly IFormNames names;
    private readonly IIngredientEffects ingredientEffects;

    public ExplorerData(IFormNames? names = null, IIngredientEffects? ingredientEffects = null)
    {
        this.names = names ?? NoGameData.Instance;
        this.ingredientEffects = ingredientEffects ?? NoGameData.Instance;
    }

    private string Nm(uint id) => names.Name(id) ?? Py.Hex(id);

    private static uint Fid(object? v) => v switch
    {
        FormId f => f.Value,
        long l => (uint)l,
        _ => throw new InvalidCastException($"not a form ID: {v}"),
    };

    /// <summary>
    /// A decoded global data entry. A save whose tables leave one out (a crafted or damaged file; every
    /// real save seen has them all) fails with a DecodeException, as save files are untrusted input.
    /// </summary>
    private static object Global(Dictionary<int, object?> gd, int type) =>
        gd.TryGetValue(type, out var v) && v is not null
            ? v
            : throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture,
                $"global data type {type} ({GlobalData.TypeNames.GetValueOrDefault((uint)type, "?")}) is missing from the save"));

    private static long L(object? v) => (long)v!;

    private static double D(object? v) => (double)v!;

    private static Record R(object? v) => (Record)v!;

    private static List<object?> Lst(object? v) => (List<object?>)v!;

    /// <summary>Build the explorer record for a save file on disk, in the Python reference's shape.</summary>
    public Record Build(string path) => Read(SaveFileReader.ReadSave(path)).ToRecord();

    /// <summary>Build the explorer record for a decoded save, in the Python reference's shape.</summary>
    public Record Build(SaveFile save) => Read(save).ToRecord();

    /// <summary>Build the explorer record for a save file on disk.</summary>
    public ExplorerRecord Read(string path, ExplorerSections sections = ExplorerSections.All) => Read(SaveFileReader.ReadSave(path), sections);

    /// <summary>
    /// Build the explorer record for a decoded save. <paramref name="sections"/> leaves out the costly
    /// parts a caller does not need (in Save 7, decoding the forms for map markers and followers takes
    /// most of the time); a section left out is empty in the record, not missing from the save.
    /// </summary>
    public ExplorerRecord Read(SaveFile save, ExplorerSections sections = ExplorerSections.All)
    {
        ArgumentNullException.ThrowIfNull(save);
        var withExtraData = (sections & (ExplorerSections.MapMarkers | ExplorerSections.Followers)) != 0 ? WithExtraData(save) : [];
        var types = (sections & ExplorerSections.Quests) != 0 ? DecodedTypes : [];
        var data = SaveDecoder.Decode(save, types, withExtraData, lenientPlayerTail: true);
        var h = save.Header;
        var gd = new Dictionary<int, object?>();
        foreach (var (k, v) in R(data["global_data"]))
        {
            gd[int.Parse(k, CultureInfo.InvariantCulture)] = R(v).Get("decoded");
        }

        var header = new ExplorerHeader(
            h.Version, h.SaveNumber, h.PlayerName, h.PlayerLevel, h.PlayerLocation, h.GameDate, h.PlayerRaceEditorId,
            h.PlayerSex, h.PlayerCurExp, h.PlayerLvlUpExp, Py.DateTimeStr(h.SavedAt()), h.ShotWidth, h.ShotHeight);

        var stats = new OrderedDictionary<string, long>(StringComparer.Ordinal);
        var statCategories = new OrderedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var s in Lst(Global(gd, 0)).Cast<Record>())
        {
            if (L(s["value"]) != 0)
            {
                stats[(string)s["name"]!] = L(s["value"]);
                statCategories[(string)s["name"]!] = L(s["category"]);
            }
        }

        var player = R(R(data["player"])["data"]);
        var (playerState, playerStateError) = PlayerStateOf(player);

        var byType = save.ChangeForms.GroupBy(cf => cf.Type).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var playerCf = save.ChangeForm(RefIdResolver.PlayerRef, ChangeFlags.TypeCodes["ACHR"])!;

        var gvars = new Dictionary<uint, double>();
        foreach (var g in Lst(Global(gd, 3)).Cast<Record>())
        {
            gvars[Fid(g["form_id"])] = D(g["value"]);
        }

        var needs = new OrderedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var (k, id) in SurvivalNeeds)
        {
            if (gvars.TryGetValue(id, out var v))
            {
                needs[k] = Py.Round(v, 2);
            }
        }

        var potionTables = R(Global(gd, 4));
        var madeNames = MadeNames(potionTables);
        var followers = new OrderedDictionary<string, IReadOnlyList<InventoryItem>?>(StringComparer.Ordinal);
        foreach (var cf in Lst(data["change_forms"]).Cast<Record>())
        {
            if ((sections & ExplorerSections.Followers) != 0 && (string)cf["type"]! == "ACHR" && cf.Get("data") is Record d
                && ContainsFormId(d.Get("extra_data") ?? new List<object?>(), FollowerQuest))
            {
                followers[Py.Hex(Fid(cf["form_id"]))] = d.TryGetValue("inventory", out var fi) ? Inventory(Lst(fi), madeNames) : null;
            }
        }

        var made = new OrderedDictionary<string, IReadOnlyList<PlayerMadeItem>>(StringComparer.Ordinal);
        foreach (var (kind, key) in new[]
        {
            ("weaponEnch", "weapon_ench_table"), ("armourEnch", "armour_ench_table"),
            ("potion", "potion_table"), ("poison", "poison_table"),
        })
        {
            var list = new List<PlayerMadeItem>();
            foreach (var e in Lst(potionTables[key]).Cast<Record>())
            {
                var effects = Lst(e["effects"]).Cast<Record>().Select(x =>
                {
                    var info = R(x["info"]);
                    return string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Nm(Fid(x["effect_id"]))} mag {Py.G(D(info["magnitude"]))} dur {L(info["duration"])}s");
                }).ToList();
                list.Add(new PlayerMadeItem(Py.Hex(Fid(e["ref_id"])), effects));
            }

            if (list.Count > 0)
            {
                made[kind] = list;
            }
        }

        var loc = R(Global(gd, 1));
        var ws = Fid(loc["world_space1"]);
        var cell = Fid(loc["world_space2"]);
        var position = new Position(
            Py.Hex(ws), Nm(ws), Py.Hex(cell), cell == ws, L(loc["coor_x"]), L(loc["coor_y"]),
            Py.RoundToInt(D(loc["pos_x"])), Py.RoundToInt(D(loc["pos_y"])), Py.RoundToInt(D(loc["pos_z"])));

        GameTime? gameTime = null;
        if (gvars.TryGetValue(GameYear, out var year))
        {
            var hr = gvars.GetValueOrDefault(GameHour, 0);
            gameTime = new GameTime(
                string.Create(CultureInfo.InvariantCulture, $"4E {(long)year}"),
                (long)gvars.GetValueOrDefault(GameMonth, 0),
                (long)gvars.GetValueOrDefault(GameDay, 0),
                string.Create(CultureInfo.InvariantCulture, $"{(long)hr:D2}:{Py.RoundToInt(PyMod(hr, 1) * 60) % 60:D2}"),
                Py.Round(gvars.GetValueOrDefault(GameDaysPassed, 0), 2));
        }

        var ing = new List<KnownIngredient>();
        foreach (var cf in byType.GetValueOrDefault("INGR", []))
        {
            // HEURISTIC: with CHANGE_INGREDIENT_USE the body starts with a uint32 bitmask of known
            // effects (bit 0 = first effect).
            if ((cf.ChangeFlags & CHANGE_INGREDIENT_USE) != 0 && cf.Data.Length >= 4)
            {
                var m = BinaryPrimitives.ReadUInt32LittleEndian(cf.Data);
                var effs = ingredientEffects.Effects(cf.FormId);
                var effects = Enumerable.Range(0, 4).Select(k => new IngredientEffectState(
                    effs is not null && k < effs.Length ? effs[k] : string.Create(CultureInfo.InvariantCulture, $"effect {k + 1}"),
                    ((m >> k) & 1) != 0)).ToList();
                ing.Add(new KnownIngredient(Py.Hex(cf.FormId), Nm(cf.FormId), m, effects));
            }
        }

        var clearedForms = byType.GetValueOrDefault("LCTN", [])
            .Where(cf => (cf.ChangeFlags & CHANGE_LOCATION_CLEARED) != 0)
            .OrderBy(cf => Nm(cf.FormId), StringComparer.Ordinal)
            .ThenBy(cf => cf.FormId)
            .ToList();
        var cleared = clearedForms.Select(cf => Nm(cf.FormId)).ToList();
        var playerBase = data["player_base"] as Record;
        var factions = (playerBase?.Get("data") as Record)?.Get("factions") as List<object?> ?? [];

        return new ExplorerRecord
        {
            Header = header,
            Plugins = save.Plugins,
            Light = save.LightPlugins,
            Stats = stats,
            StatCategories = statCategories,
            Player = playerState,
            PlayerStateError = playerStateError,
            ActiveEffects = ActiveEffects(playerCf.Data, SafeResolve(save.Resolver)),
            SurvivalNeedsInferred = needs,
            Favourites = [.. Lst(R(Global(gd, 109))["favorited_magics"]).Select(f => SpellName(Fid(f)))],
            Inventory = player.TryGetValue("inventory", out var inv) ? Inventory(Lst(inv), madeNames) : [],
            FollowerQuestActors = followers,
            PlayerMade = made,
            Position = position,
            GameTime = gameTime,
            CrimeInferred = [.. byType.GetValueOrDefault("FACT", []).Select(Crime).OfType<CrimeCounters>()],
            IngredientsKnown = [.. ing.OrderBy(i => i.Name, StringComparer.Ordinal)],
            BooksRead = [.. byType.GetValueOrDefault("BOOK", [])
                .Where(cf => (cf.ChangeFlags & CHANGE_BOOK_READ) != 0)
                .Select(cf => new BookRead(Py.Hex(cf.FormId), Nm(cf.FormId), (cf.ChangeFlags & CHANGE_BOOK_TEACHES) != 0))
                .OrderBy(b => b.Name, StringComparer.Ordinal)],
            LocationsCleared = cleared,
            LocationsClearedIds = [.. clearedForms.Select(cf => Py.Hex(cf.FormId))],
            WordWallsInferred = [.. cleared.Where(ExplorerTables.WordWalls.ContainsKey).Select(l => new WordWall(l, ExplorerTables.WordWalls[l]))],

            // HEURISTIC: WOOP bodies; byte 2 non-zero read as "unlocked"
            WordsOfPower = [.. byType.GetValueOrDefault("WOOP", []).Select(cf => new WordOfPower(Py.Hex(cf.FormId), Nm(cf.FormId), cf.Data.Length > 2 && cf.Data[2] != 0))],
            Quests = [.. Quests(Lst(data["change_forms"])).OrderBy(q => q.Name, StringComparer.Ordinal)],
            EnchantmentsKnownInferred = [.. byType.GetValueOrDefault("ENCH", []).Select(cf => Nm(cf.FormId)).Distinct().Order(StringComparer.Ordinal)],
            FactionsInferred = [.. factions.Cast<Record>().Select(f =>
            {
                var id = Fid(f["faction_id"]);
                return new FactionRank(Py.Hex(id), ExplorerTables.Factions.TryGetValue(id, out var n) ? n : Nm(id), L(f["rank"]));
            })],
            MapMarkersInferred = (sections & ExplorerSections.MapMarkers) != 0 ? MapMarkers(Lst(data["change_forms"])) : [],
            DragonSoulsUnspentDerived = stats.GetValueOrDefault("Dragon Souls Collected") - stats.GetValueOrDefault("Words Of Power Unlocked"),
        };
    }

    /// <summary>
    /// The REFR and ACHR forms whose bodies can hold extra data. The explorer reads REFRs and ACHRs
    /// only for extra data (map markers, the follower quest), and UESP's REFR and ACHR pages give
    /// the change flags that bring it (<see cref="ChangeForms.RefrExtraFlags"/>,
    /// <see cref="ChangeForms.AchrExtraFlags"/>), so the rest need not be decoded. In Save 7 this
    /// skips about 9,000 of 26,000 forms; the record is the same either way.
    /// </summary>
    private static HashSet<uint> WithExtraData(SaveFile save)
    {
        var refr = TypeCodes["REFR"];
        var achr = TypeCodes["ACHR"];
        var ids = new HashSet<uint>();
        foreach (var cf in save.ChangeForms)
        {
            if ((cf.TypeCode == refr && (cf.ChangeFlags & ChangeForms.RefrExtraFlags) != 0)
                || (cf.TypeCode == achr && (cf.ChangeFlags & ChangeForms.AchrExtraFlags) != 0))
            {
                ids.Add(cf.FormId);
            }
        }

        return ids;
    }

    private static double PyMod(double a, double b)
    {
        var r = a % b;
        return r != 0 && (r < 0) != (b < 0) ? r + b : r;
    }

    // The app's own spell and perk names first (they label hidden and stone perks), then the names
    // source, so spells and perks from the game's plugins (DLC, Creation Club, mods) are named too.
    private string SpellName(uint id) => ExplorerTables.Spells.TryGetValue(id, out var n) ? n : Nm(id);

    private (PlayerState? State, string? Error) PlayerStateOf(Record player)
    {
        if (player.Get("inferred") is not Record inf)
        {
            return (null, player.Get("inferred_error") as string ?? "player state not decoded");
        }

        var perks = Lst(inf["perks"]).Cast<Record>().Select(p =>
        {
            var id = Fid(p["perk"]);
            var rank = L(p["rank"]);
            var name = ExplorerTables.Perks.TryGetValue(id, out var n) ? n : Nm(id);
            return rank == 1 ? name : string.Create(CultureInfo.InvariantCulture, $"{name} r{rank}");
        }).ToList();
        var spells = Lst(inf["spells"]).Select(s => SpellName(Fid(s))).Distinct().Order(StringComparer.Ordinal).ToList();

        var head = R(inf["process_head"]);
        var av1 = ActorValues(Lst(head["actor_values_1"]));
        var av2 = ActorValues(Lst(head["actor_values_2"]));
        var @base = ActorValues(Lst(inf["base_actor_values"]));
        var baseAttrs = new OrderedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var (i, n) in ExplorerTables.AttributeAvs)
        {
            if (@base.TryGetValue(i, out var v))
            {
                baseAttrs[n] = Py.Round(v, 2);
            }
        }

        return (new PlayerState(perks, spells, SkillRecord(av1), SkillRecord(av2), Attr(av1), Attr(av2), baseAttrs, SkillRecord(@base)), null);

        static OrderedDictionary<string, double> Attr(Dictionary<long, double> av)
        {
            var r = new OrderedDictionary<string, double>(StringComparer.Ordinal);
            foreach (var (i, n) in ExplorerTables.AttributeAvs.Where(a => a.Index is 24 or 25 or 26))
            {
                if (av.TryGetValue(i, out var v))
                {
                    r[n] = Py.Round(v, 2);
                }
            }

            return r;
        }
    }

    private static Dictionary<long, double> ActorValues(List<object?> list)
    {
        var map = new Dictionary<long, double>();
        foreach (var e in list.Cast<Record>())
        {
            map[L(e["actor_value"])] = D(e["value"]);
        }

        return map;
    }

    private static OrderedDictionary<string, long> SkillRecord(Dictionary<long, double> av)
    {
        var r = new OrderedDictionary<string, long>(StringComparer.Ordinal);
        for (var i = 0; i < ExplorerTables.Skills.Count; i++)
        {
            if (av.TryGetValue(6 + i, out var v))
            {
                r[ExplorerTables.Skills[i]] = Py.RoundToInt(v);
            }
        }

        return r;
    }

    private static bool ContainsFormId(object? value, uint formId) => value switch
    {
        Record r => r.Values.Any(v => ContainsFormId(v, formId)),
        List<object?> l => l.Any(v => ContainsFormId(v, formId)),
        FormId f => f.Value == formId,
        long n => n == formId,
        _ => false,
    };

    /// <summary>
    /// Labels for potions and poisons the player made (forms the save created, FF......), which no
    /// plugin names: "Player-made potion: " and the effects in stored order. Not the game's own name,
    /// which UESP says comes from the most valuable effect; the effects' values are not known here.
    /// </summary>
    private Dictionary<uint, string> MadeNames(Record potionTables)
    {
        var names = new Dictionary<uint, string>();
        foreach (var (kind, key) in new[] { ("potion", "potion_table"), ("poison", "poison_table") })
        {
            foreach (var e in Lst(potionTables[key]).Cast<Record>())
            {
                var effects = Lst(e["effects"]).Cast<Record>().Select(x => Nm(Fid(x["effect_id"]))).Distinct(StringComparer.Ordinal);
                names[Fid(e["ref_id"])] = $"Player-made {kind}: {string.Join(", ", effects)}";
            }
        }

        return names;
    }

    private List<InventoryItem> Inventory(List<object?> items, Dictionary<uint, string> made)
    {
        var rows = new List<InventoryItem>();
        foreach (var it in items.Cast<Record>())
        {
            var id = Fid(it["item"]);
            var entries = Lst(it["extra_datas"]).SelectMany(Lst).Cast<Record>().ToList();
            var worn = entries.Any(e => L(e["type"]) is ExtraWorn or ExtraWornLeft);
            var owner = entries.FirstOrDefault(e => L(e["type"]) == ExtraOwnership) is { } o ? Fid(o["owner"]) : (uint?)null;
            rows.Add(new InventoryItem(
                made.TryGetValue(id, out var m) ? m : Nm(id),
                Py.Hex(id),
                L(it["item_count"]),
                worn,
                owner is { } ow ? Py.Hex(ow) : null,
                owner is { } on ? Nm(on) : null));
        }

        return rows;
    }

    private static Func<int, uint> SafeResolve(RefIdResolver resolver) => raw =>
    {
        try
        {
            return resolver.Resolve(raw);
        }
        catch (DecodeException)
        {
            return 0;
        }
    };

    /// <summary>
    /// HEURISTIC (old parser): scan the player's ACHR body for records 03 00 00 00, spell RefID,
    /// effect index, uint8, A8, float elapsed, float magnitude, float duration, uint32 flags, ...,
    /// caster and target RefIDs (40 00 14 = player), 3 bytes, source item RefID. Flag 0x8000 =
    /// inactive (conditions not met).
    /// </summary>
    private List<ActiveEffect> ActiveEffects(byte[] d, Func<int, uint> resolve)
    {
        ReadOnlySpan<byte> casterTarget = [0x40, 0x00, 0x14, 0x40, 0x00, 0x14];
        var output = new List<ActiveEffect>();
        for (var p = 0; p < d.Length - 40; p++)
        {
            if (d[p] != 3 || d[p + 1] != 0 || d[p + 2] != 0 || d[p + 3] != 0 || d[p + 9] != 0xA8)
            {
                continue;
            }

            var mag = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(p + 14));
            var fl = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p + 22));
            var windowEnd = Math.Min(d.Length, p + 60);
            var rel = d.AsSpan(p, windowEnd - p).IndexOf(casterTarget);
            var q = rel >= 0 ? p + rel : -1;
            var src = q > 0 && q + 12 <= d.Length ? resolve((d[q + 9] << 16) | (d[q + 10] << 8) | d[q + 11]) : 0u;
            var spell = resolve((d[p + 4] << 16) | (d[p + 5] << 8) | d[p + 6]);
            output.Add(new ActiveEffect(
                Nm(spell),
                d[p + 7],
                Py.Round(mag, 3),
                (fl & 0x8000) == 0,
                fl.ToString("X8", CultureInfo.InvariantCulture),
                src != 0 ? Nm(src) : null));
        }

        return output;
    }

    /// <summary>
    /// HEURISTIC: FACT body = reactions (CHANGE_FACTION_REACTIONS: vsval n, n x 11 bytes), faction
    /// flags uint32 (CHANGE_FACTION_FLAGS), then with CHANGE_FACTION_CRIME_COUNTS two uint32 counters
    /// whose meaning is not confirmed.
    /// </summary>
    private static CrimeCounters? Crime(ChangeForm cf)
    {
        if (!ExplorerTables.Crime.TryGetValue(cf.FormId, out var hold) || (cf.ChangeFlags & CHANGE_FACTION_CRIME_COUNTS) == 0)
        {
            return null;
        }

        var r = new Reader(cf.Data);
        try
        {
            if ((cf.ChangeFlags & CHANGE_FACTION_REACTIONS) != 0)
            {
                r.Bytes(11L * r.VsVal());
            }

            if ((cf.ChangeFlags & CHANGE_FACTION_FLAGS) != 0)
            {
                r.UInt32();
            }

            var a = r.UInt32();
            var b = r.UInt32();
            return new CrimeCounters(hold, Py.Hex(cf.FormId), a, b);
        }
        catch (DecodeException)
        {
            return null;
        }
    }

    private IEnumerable<QuestState> Quests(List<object?> changeForms)
    {
        foreach (var cf in changeForms.Cast<Record>())
        {
            if ((string)cf["type"]! != "QUST" || (L(cf["change_flags"]) & CHANGE_QUEST_FLAGS) == 0
                || cf.Get("data") is not Record q)
            {
                continue;
            }

            var qf = L(q["quest_flags"]);
            var stages = q.Get("quest_stages") as List<object?> ?? [];
            var done = stages.Cast<Record>().Where(s => (L(s["stage_status_bool"]) & 1) != 0)
                .Select(s => L(s["stage"])).Order().ToList();
            // quest flag bits (CommonLibSSE naming, recalled, not checked): 0x1 enabled, 0x2 completed, 0x40 failed
            var state = (qf & 2) != 0 ? "completed" : (qf & 0x40) != 0 ? "failed" : (qf & 1) != 0 ? "running" : "stopped";
            // INFERRED: each stored objective pair is (objective index, state); the index matches the
            // quest's QOBJ numbers and the state takes values 1-4 in the test saves.
            var objectives = (q.Get("quest_objectives") as List<object?> ?? []).Cast<Record>()
                .Select(o => new QuestObjectiveState(L(o["unk"]), L(o["unk2"]))).ToList();
            var id = Fid(cf["form_id"]);
            yield return new QuestState(
                Py.Hex(id),
                Nm(id),
                qf.ToString("X4", CultureInfo.InvariantCulture),
                state,
                done,
                done.Count > 0 ? done[^1] : null,
                stages.Count,
                objectives);
        }
    }

    private List<MapMarkerState> MapMarkers(List<object?> changeForms)
    {
        var markers = new List<MapMarkerState>();
        foreach (var cf in changeForms.Cast<Record>())
        {
            if ((string)cf["type"]! != "REFR" || cf.Get("data") is not Record d)
            {
                continue;
            }

            var mm = (d.Get("extra_data") as List<object?> ?? []).Cast<Record>()
                .Where(e => L(e["type"]) == ExtraMapMarker).ToList();
            if (mm.Count == 0)
            {
                continue;
            }

            var id = Fid(cf["form_id"]);
            var init = R(d["initial"]);
            var pos = init.Get("cell") is FormId c && c.Value == Tamriel ? Lst(init["pos"]).Select(v => Py.RoundToInt(D(v))).ToList() : null;
            markers.Add(new MapMarkerState(Py.Hex(id), Nm(id), L(mm[0]["unk"]), pos));
        }

        return markers;
    }
}

/// <summary>Parts of the explorer record that cost noticeably more than the rest to build.</summary>
[Flags]
public enum ExplorerSections
{
    /// <summary>None of the costly parts: header, player, inventory, statistics and the rest only.</summary>
    None = 0,

    /// <summary>The quests (every QUST form decoded).</summary>
    Quests = 1,

    /// <summary>The map markers (REFR forms with extra data decoded).</summary>
    MapMarkers = 2,

    /// <summary>The follower quest's actors and their inventories (ACHR forms with extra data decoded).</summary>
    Followers = 4,

    All = Quests | MapMarkers | Followers,
}

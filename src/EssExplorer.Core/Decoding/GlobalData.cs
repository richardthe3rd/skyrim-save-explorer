using System.Globalization;
using static EssExplorer.Core.Decoding.L;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// Global data decoders (UESP "Save File Format/&lt;name&gt;" pages, one per type). Types without
/// a decoder return null. Each decoder must consume its data exactly.
/// </summary>
public static class GlobalData
{
    public static readonly IReadOnlyDictionary<uint, string> TypeNames = new Dictionary<uint, string>
    {
        [0] = "Misc Stats",
        [1] = "Player Location",
        [2] = "TES",
        [3] = "Global Variables",
        [4] = "Created Objects",
        [5] = "Effects",
        [6] = "Weather",
        [7] = "Audio",
        [8] = "SkyCells",
        [100] = "Process Lists",
        [101] = "Combat",
        [102] = "Interface",
        [103] = "Actor Causes",
        [104] = "Unknown 104",
        [105] = "Detection Manager",
        [106] = "Location MetaData",
        [107] = "Quest Static Data",
        [108] = "StoryTeller",
        [109] = "Magic Favorites",
        [110] = "PlayerControls",
        [111] = "Story Event Manager",
        [112] = "Ingredient Shared",
        [113] = "MenuControls",
        [114] = "MenuTopicManager",
        [1000] = "Temp Effects",
        [1001] = "Papyrus",
        [1002] = "Anim Objects",
        [1003] = "Timer",
        [1004] = "Synchronized Animations",
        [1005] = "Main",
    };

    public static readonly IReadOnlyList<string> MiscStatCategories =
        ["General", "Quest", "Combat", "Magic", "Crafting", "Crime", "DLC"];

    /// <summary>Misc Stats (0): count uint32; {name wstring; category uint8; value int32}[count].</summary>
    public static List<object?> DecodeMiscStats(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        var n = r.Count(r.UInt32(), 7, "misc stats");
        var list = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            list.Add(new Record { ["name"] = r.WString(), ["category"] = (long)r.UInt8(), ["value"] = (long)r.Int32() });
        }

        return list;
    }

    private static readonly StructLayout PlayerLocationLayout = Struct(
        ("next_objectid", U32),
        ("world_space1", Ref),
        ("coor_x", I32),
        ("coor_y", I32),
        ("world_space2", Ref),
        ("pos_x", F32),
        ("pos_y", F32),
        ("pos_z", F32));

    /// <summary>
    /// Player Location (1): nextObjectid uint32; worldSpace1 RefID; coorX, coorY int32; worldSpace2
    /// RefID; posX, posY, posZ float32; unk uint8 (UESP: "vsval? It seems absent in 9th version").
    /// </summary>
    public static Record DecodePlayerLocation(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        var record = PlayerLocationLayout.ReadStruct(r, ctx);
        if (!r.AtEnd)
        {
            record["unk"] = (long)r.UInt8();
        }

        return record;
    }

    /// <summary>Global Variables (3): count vsval; {formID RefID; value float32}[count].</summary>
    public static List<object?> DecodeGlobalVariables(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(ctx);
        var n = r.Count(r.VsVal(), 7, "global variables");
        var list = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            list.Add(new Record { ["form_id"] = ctx.RefId(r), ["value"] = r.Float32() });
        }

        return list;
    }

    private static readonly StructLayout Enchantment = Struct(
        ("ref_id", Ref),
        ("times_used", U32),
        ("effects", VsArray(Struct(
            ("effect_id", Ref),
            ("info", Struct(("magnitude", F32), ("duration", U32), ("area", U32))),
            ("price", F32)))));

    private static readonly StructLayout CreatedObjects = Struct(
        ("weapon_ench_table", VsArray(Enchantment)),
        ("armour_ench_table", VsArray(Enchantment)),
        ("potion_table", VsArray(Enchantment)),
        ("poison_table", VsArray(Enchantment)));

    private static readonly StructLayout Effects = Struct(
        ("image_space_modifiers", VsArray(Struct(
            ("strength", F32),
            ("timestamp", F32),
            ("unknown", U32),
            ("effect_id", Ref)))),
        ("unknown1", F32),
        ("unknown2", F32));

    private static readonly StructLayout MagicFavorites = Struct(
        ("favorited_magics", VsArray(Ref)),
        ("magic_hot_keys", VsArray(Ref)));

    /// <summary>Ingredient Shared (112): count uint32; {ingredient0, ingredient1 RefID}[count].</summary>
    public static List<object?> DecodeIngredientShared(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(ctx);
        var n = r.Count(r.UInt32(), 6, "ingredient pairs");
        var list = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            list.Add(new Record { ["ingredient0"] = ctx.RefId(r), ["ingredient1"] = ctx.RefId(r) });
        }

        return list;
    }

    private static readonly Dictionary<uint, Func<Reader, DecodeContext, object?>> Decoders = new()
    {
        [0] = DecodeMiscStats,
        [1] = DecodePlayerLocation,
        [3] = DecodeGlobalVariables,
        [4] = CreatedObjects.ReadStruct,
        [5] = Effects.ReadStruct,
        [109] = MagicFavorites.ReadStruct,
        [112] = DecodeIngredientShared,
    };

    /// <summary>Decode one global data entry, or return null if its type has no decoder.</summary>
    public static object? Decode(uint type, byte[] data, DecodeContext ctx)
    {
        if (!Decoders.TryGetValue(type, out var decoder))
        {
            return null;
        }

        var name = TypeNames.TryGetValue(type, out var n) ? n : "?";
        var r = new Reader(data, context: string.Create(CultureInfo.InvariantCulture, $"global data {type} ({name})"));
        var value = decoder(r, ctx);
        r.ExpectEnd();
        return value;
    }
}

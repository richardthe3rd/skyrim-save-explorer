using System.Globalization;
using static EssExplorer.Core.Decoding.L;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// Extra data (UESP "Skyrim Mod:Save File Format/Extra data"):
/// <c>count vsval; struct { uint8 type; &lt;layout for type&gt; }[count]</c>.
/// </summary>
/// <remarks>
/// Names and layouts are UESP's; where FallrimTools/ReSaver (ChangeFormExtraDataData.java)
/// differs, the note says so. Types with no complete layout in either source throw: the rest of
/// the record cannot be located safely after one.
/// </remarks>
public static class ExtraData
{
    private const int NoArrowData = 0xFFFF; // AttachedArrows3D: unknU16 value after which nothing follows
    private const int TextDisplayHasText = -2; // TextDisplayData: unk value that (with null refs) carries text
    private const int PackageDataNone = 0xFF; // PackageData: unk == -1 (as uint8) means no package data

    /// <summary>vsval count; uint8 data[count] (opaque blocks: Havok, animation, magic target data).</summary>
    public static object? ReadVsBytes(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Bytes(r.Count(r.VsVal(), 1, "byte array"));
    }

    public static readonly StructLayout NonActorMagicCasterData = Struct(
        ("unk", U32), ("ref", Ref), ("unk2", U32), ("unk3", U32), ("ref2", Ref), ("unk4", F32));

    public static readonly StructLayout NonActorMagicCaster = Struct(
        ("data", NonActorMagicCasterData), ("ref", Ref), ("ref2", Ref));

    private static readonly StructLayout MagicTarget = Struct(
        ("ref", Ref), ("unk", U8), ("unk2", Vs), ("data", Func(ReadVsBytes)));

    private static readonly StructLayout InfoGeneralTopic = Struct(
        ("unk", WStr), ("bytes", Bytes(5)), ("refs", Fixed(4, Ref)));

    private static readonly StructLayout GroupConstraint = Struct(
        ("unk", U32), ("ref", Ref), ("string", WStr), ("string2", WStr),
        ("floats", Floats(3)), ("floats2", Floats(3)), ("unk2", U32), ("unk3", F32));

    private static readonly StructLayout DismemberedLimbData = Struct(("unk", Bytes(4)), ("refs", VsArray(Ref)));

    private static readonly StructLayout DismemberedLimbs = Struct(
        ("unk", U16), ("unk2", U32), ("unk3", U32), ("unk4", U8), ("ref", Ref),
        ("limb_data", VsArray(DismemberedLimbData)));

    private static readonly StructLayout SayToTopicInfoData2 = Struct(
        ("text1", WStr), ("text2", WStr), ("unk", U32), ("unk2", U32), ("unk3", U8),
        ("refs", Fixed(3, Ref)), ("unk4", U8));

    private static readonly StructLayout SayToTopicInfoData = Struct(
        ("data2", VsArray(SayToTopicInfoData2)), ("unk", U16), ("refs", Fixed(4, Ref)));

    /// <summary>
    /// AttachedArrows3D data: ref refID; then, if ref != 0: unknU16 uint16, and unless that is
    /// 0xFFFF, unk2 uint32 and unks float[8].
    /// </summary>
    private static object? AttachedArrows3DData(Reader r, DecodeContext ctx)
    {
        var @ref = ctx.RefId(r);
        var record = new Record { ["ref"] = @ref };
        if (!@ref.IsNull)
        {
            var unknU16 = r.UInt16();
            record["unkn_u16"] = (long)unknU16;
            if (unknU16 != NoArrowData)
            {
                record["unk2"] = (long)r.UInt32();
                record["unks"] = r.Floats(8);
            }
        }

        return record;
    }

    private static readonly StructLayout AttachedArrows3D = Struct(
        ("arrows", VsArray(Func(AttachedArrows3DData))), ("unk", U16), ("unk1", U16));

    /// <summary>TextDisplayData: refID ref1, ref2; sint32 unk; wstring text only if unk == -2 and both refs are null.</summary>
    private static object? TextDisplayData(Reader r, DecodeContext ctx)
    {
        var ref1 = ctx.RefId(r);
        var ref2 = ctx.RefId(r);
        var unk = r.Int32();
        var record = new Record { ["ref1"] = ref1, ["ref2"] = ref2, ["unk"] = (long)unk };
        if (unk == TextDisplayHasText && ref1.IsNull && ref2.IsNull)
        {
            record["text"] = r.WString();
        }

        return record;
    }

    /// <summary>LeveledCreature: refID unk1, unk2; uint32 NPC change flags; then an NPC_ body with those flags.</summary>
    private static object? LeveledCreature(Reader r, DecodeContext ctx)
    {
        var unk1 = ctx.RefId(r);
        var unk2 = ctx.RefId(r);
        var flags = r.UInt32();
        return new Record
        {
            ["unk1"] = unk1,
            ["unk2"] = unk2,
            ["npc_change_flags"] = (long)flags,
            ["npc"] = Npc.DecodeBody(r, flags, ctx),
        };
    }

    /// <summary>
    /// TresPassPackage. UESP: refId unk; "if refId != 0, more data follows. To be updated."
    /// The null case is complete; a non-null refID throws (the rest is undocumented).
    /// </summary>
    private static object? TresPassPackage(Reader r, DecodeContext ctx)
    {
        var unk = ctx.RefId(r);
        if (!unk.IsNull)
        {
            throw r.Fail("extra data TresPassPackage: layout after a non-null refID is undocumented");
        }

        return new Record { ["unk"] = unk };
    }

    /// <summary>
    /// PackageData. UESP: uint8 unk; "if unk != -1, then package data follows. To be updated."
    /// unk == 0xFF is complete; otherwise the layout is undocumented and this throws.
    /// </summary>
    private static object? PackageData(Reader r, DecodeContext ctx)
    {
        var unk = r.UInt8();
        if (unk != PackageDataNone)
        {
            throw r.Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"extra data PackageData: unk = 0x{unk:X2}; the package data that follows is undocumented"));
        }

        return new Record { ["unk"] = (long)unk };
    }

    private static readonly StructLayout FollowerSwimBreadcrumb = Struct(
        ("unks2", Floats(3)), ("ref", Ref), ("unks3", Floats(3)), ("ref2", Ref), ("unk2", U8));

    private static readonly StructLayout None = Struct();

    /// <summary>type to (UESP name, layout). An empty struct means the type carries no data.</summary>
    public static readonly IReadOnlyDictionary<int, (string Name, Layout Layout)> Types =
        new Dictionary<int, (string, Layout)>
        {
            [22] = ("Worn", None),
            [23] = ("WornLeft", None),
            [24] = ("PackageStartLocation", Struct(("unk", Ref), ("pos", Floats(3)), ("unk1", F32))),
            [25] = ("Package", Struct(("unk", Ref), ("unk2", Ref), ("unk3", U32), ("unk4", Bytes(3)))),
            [26] = ("TresPassPackage", Func(TresPassPackage)),
            [27] = ("RunOncePacks", Struct(("packs", VsArray(Struct(("id", Ref), ("unk", U8)))))),
            [28] = ("ReferenceHandle", Struct(("id", Ref))),
            [29] = ("unknown29", None),
            [30] = ("LevCreaModifier", Struct(("mod", U32))),
            [31] = ("Ghost", Struct(("unk", U8))),
            [32] = ("Unknown32", None), // ReSaver only
            [33] = ("Ownership", Struct(("owner", Ref))),
            [34] = ("Global", Struct(("unk", Ref))),
            [35] = ("Rank", Struct(("rank_id", Ref))),
            [36] = ("Count", Struct(("count", U16))),
            [37] = ("Health", Struct(("health", F32))),
            [39] = ("TimeLeft", Struct(("time", U32))),
            [40] = ("Charge", Struct(("charge", F32))),
            [42] = ("Lock", Struct(("unks", Bytes(2)), ("unk_id", Ref), ("unks2", Fixed(2, U32)))),
            [43] = ("Teleport", Struct(("unk", Floats(3)), ("unk2", Floats(3)), ("unk3", U8), ("ref", Ref))),
            [44] = ("MapMarker", Struct(("unk", U8))),
            [45] = ("LeveledCreature", Func(LeveledCreature)),
            [46] = ("LeveledItem", Struct(("unk", U32), ("unk2", U8))),
            [47] = ("Scale", Struct(("scale", F32))),
            [49] = ("NonActorMagicCaster", NonActorMagicCaster),
            [50] = ("NonActorMagicTarget", Struct(("ref", Ref), ("targets", VsArray(MagicTarget)))),
            [52] = ("PlayerCrimeList", Struct(("crimes", VsArray(Struct(("unk", U32), ("unk2", U32)))))),
            [53] = ("Unknown53", None), // ReSaver only
            [56] = ("ItemDropper", Struct(("unk", Ref))),
            [61] = ("CannotWear", None), // ReSaver reads a refID here
            [62] = ("ExtraPoison", Struct(("ref", Ref), ("unk", U32))),
            [68] = ("FriendHits", Struct(("unk", VsArray(F32)))),
            [69] = ("HeadingTarget", Struct(("target_id", Ref))),
            [72] = ("StartingWorldOrCell", Struct(("world_or_cell_id", Ref))), // UESP spells it "wordOrCellID"
            [73] = ("Hotkey", Struct(("key", U8))),
            [76] = ("InfoGeneralTopic", InfoGeneralTopic),
            [77] = ("HasNoRumors", Struct(("unk", U8))),
            [79] = ("TerminalState", Struct(("unks", Bytes(2)))),
            [83] = ("unknown83", Struct(("unk", U32))),
            [84] = ("CanTalkToPlayer", Struct(("flag", U8))),
            [85] = ("ObjectHealth", Struct(("health", F32))),
            [88] = ("ModelSwap", Struct(("model_id", Ref), ("unk", U32))),
            [89] = ("Radius", Struct(("radius", U32))), // ReSaver reads a float
            [91] = ("FactionChanges", Struct(
                ("changes", VsArray(Struct(("faction", Ref), ("rank", I8)))),
                ("faction2", Ref),
                ("rank2", I8))),
            [92] = ("DismemberedLimbs", DismemberedLimbs),
            [93] = ("ActorCause", Struct(("actor_cause_id", U32))),
            [101] = ("CombatStyle", Struct(("combat_style", Ref))),
            [102] = ("Unknown102", Struct(("ref1", Ref), ("ref2", Ref))), // ReSaver only ("MYSTERIOUS")
            [104] = ("OpenCloseActivateRef", Struct(("ref", Ref))),
            [106] = ("Ammo", Struct(("ammo_id", Ref), ("ammo_count", U32))),
            [108] = ("PackageData", Func(PackageData)),
            [111] = ("SayTopicInfoOnceADay", Struct(
                ("infos", VsArray(Struct(("info", Ref), ("unk1", U32), ("unk2", U32)))))),
            [112] = ("EncounterZone", Struct(("ref", Ref))),
            // UESP's row ends with SayToTopicInfoData. No type 113 occurs in the 27 Nov saves.
            [113] = ("SayToTopicInfo", Struct(
                ("ref", Ref), ("unk", U8), ("unk2", U32), ("ref2", Ref), ("data", SayToTopicInfoData))),
            [120] = ("GuardedRefData", Struct(
                ("refs", VsArray(Struct(("ref", Ref), ("unk1", U32), ("unk2", U8)))))),
            [133] = ("AshPileRef", Struct(("ref", Ref))),
            // ReSaver reads four refIDs here (marked "TEST"). UESP's layout is used: with it, all 185
            // actors carrying type 135 in the 27 Nov Save 7 decode to the end of their inventory.
            [135] = ("FollowerSwimBreadcrumbs", Struct(
                ("unks", Floats(3)),
                ("ref", Ref),
                ("unk", U32),
                ("breadcrumbs", VsArray(FollowerSwimBreadcrumb)))),
            [136] = ("AliasInstanceArray", Struct(("aliases", VsArray(Struct(("ref", Ref), ("unk", U32)))))),
            [140] = ("PromotedRef", Struct(("refs", VsArray(Ref)))),
            [142] = ("OutfitItem", Struct(("item", Ref))),
            [146] = ("SceneData", Struct(("ref", Ref))),
            [149] = ("FromAlias", Struct(("ref", Ref), ("unk", U32))),
            [150] = ("ShouldWear", Struct(("unk", U8))),
            [152] = ("AttachedArrows3D", AttachedArrows3D),
            [153] = ("TextDisplayData", Func(TextDisplayData)),
            [155] = ("Enchantment", Struct(("ref", Ref), ("unk", U16))),
            [156] = ("Soul", Struct(("unk", U8))),
            [157] = ("ForcedTarget", Struct(("target_id", Ref))),
            [159] = ("UniqueID", Struct(("id", U32), ("id2", U16))),
            [160] = ("Flags", Struct(("flags", U32))),
            [161] = ("RefrPath", Struct(("unks", Floats(18)), ("unks2", Fixed(4, U32)))),
            [164] = ("ForcedLandingMarker", Struct(("ref", Ref))),
            [169] = ("Interaction", Struct(("unk", U32), ("ref1", Ref), ("ref2", Ref), ("unk2", U8))),
            [174] = ("GroupConstraint", GroupConstraint),
            [175] = ("ScriptedAnimDependence", Struct(("deps", U32Array(Struct(("ref", Ref), ("unk", U32)))))),
            [176] = ("CachedScale", Struct(("scale1", F32), ("scale2", F32))),
        };

    // Note on ReSaver's extra "types" 0, 4, 8 and 12 ("NULL", "ExtraExtraData1-3"): ReSaver reads
    // one Extra data per inventory item, where UESP has a vsval count of Extra data structures.
    // Read UESP's way, a "type" 0/4/8/12 is the count byte of the next list, so they are not real.

    /// <summary>Read one {uint8 type; data} entry. A function layout puts its result under "data".</summary>
    public static Record ReadEntry(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        var code = r.UInt8();
        if (!Types.TryGetValue(code, out var t))
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"unknown extra data type {code}"));
        }

        var entry = new Record { ["type"] = (long)code, ["name"] = t.Name };
        if (t.Layout is StructLayout s)
        {
            s.ReadInto(r, ctx, entry);
        }
        else
        {
            entry["data"] = t.Layout.Read(r, ctx);
        }

        return entry;
    }

    /// <summary>Read an Extra data list: vsval count, then that many entries.</summary>
    public static object? Read(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        var n = r.Count(r.VsVal(), 1, "extra data");
        var list = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            list.Add(ReadEntry(r, ctx));
        }

        return list;
    }
}

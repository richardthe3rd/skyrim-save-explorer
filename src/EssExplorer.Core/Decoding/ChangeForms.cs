using System.Globalization;
using static EssExplorer.Core.Decoding.ChangeFlags;
using static EssExplorer.Core.Decoding.L;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// Change form bodies (UESP "Save File Format" Change Form, "ChangeFlags", and the REFR / ACHR /
/// NPC_ / QUST / FLST change form pages).
/// </summary>
/// <remarks>
/// Each body is a sequence of optional parts, present when the matching change flag is set, in a
/// fixed order. A body with bytes left after the documented parts either throws (strict) or keeps
/// them as "unparsed" bytes, so nothing is silently dropped.
/// </remarks>
public static class ChangeForms
{
    /// <summary>
    /// Flags that bring extra data on a REFR: UESP "Save File Format/REFR Changeform", exactly.
    /// (CHANGE_REFR_EXTRA_CREATED_ONLY is not in that list.)
    /// </summary>
    public const uint RefrExtraFlags =
        CHANGE_REFR_EXTRA_OWNERSHIP
        | CHANGE_OBJECT_EXTRA_LOCK
        | CHANGE_REFR_EXTRA_ENCOUNTER_ZONE
        | CHANGE_REFR_EXTRA_GAME_ONLY
        | CHANGE_OBJECT_EXTRA_AMMO
        | CHANGE_DOOR_EXTRA_TELEPORT
        | CHANGE_REFR_PROMOTED
        | CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN
        | CHANGE_OBJECT_EXTRA_ITEM_DATA;

    /// <summary>
    /// ... and on an ACHR. UESP's list plus LEVELED_ACTOR, which ReSaver (ChangeFormACHR.java)
    /// includes: in Save 7 (27 Nov), 2,265 actors have extra data only because of it, and their
    /// documented parts decode only with it.
    /// </summary>
    public const uint AchrExtraFlags =
        CHANGE_REFR_EXTRA_OWNERSHIP
        | CHANGE_REFR_PROMOTED
        | CHANGE_ACTOR_EXTRA_PACKAGE_DATA
        | CHANGE_ACTOR_EXTRA_MERCHANT_CONTAINER
        | CHANGE_ACTOR_EXTRA_DISMEMBERED_LIMBS
        | CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN
        | CHANGE_REFR_EXTRA_ENCOUNTER_ZONE
        | CHANGE_REFR_EXTRA_CREATED_ONLY
        | CHANGE_REFR_EXTRA_GAME_ONLY
        | CHANGE_ACTOR_LEVELED_ACTOR;

    // UESP ChangeFlags "Initial type" codes. Types 1-3 belong to CELL change forms.
    public const int InitialTypeNone = 0;
    public const int InitialTypeMoved = 4;
    public const int InitialTypeCreated = 5;
    public const int InitialTypePromoted = 6;

    /// <summary>The UESP ChangeFlags "Initial type" of a reference form (rules in UESP's order).</summary>
    public static int InitialType(uint formId, uint changeFlags)
    {
        if (formId >= RefIdResolver.CreatedFormIdBase)
        {
            return InitialTypeCreated;
        }

        if ((changeFlags & (CHANGE_REFR_PROMOTED | CHANGE_REFR_CELL_CHANGED)) != 0)
        {
            return InitialTypePromoted;
        }

        if ((changeFlags & (CHANGE_REFR_HAVOK_MOVE | CHANGE_REFR_MOVE)) != 0)
        {
            return InitialTypeMoved;
        }

        return InitialTypeNone;
    }

    /// <summary>UESP ChangeFlags "Initial type" layouts (1-3 are CELL types, listed for completeness).</summary>
    public static readonly IReadOnlyDictionary<int, StructLayout> InitialLayouts = new Dictionary<int, StructLayout>
    {
        [InitialTypeNone] = Struct(),
        [1] = Struct(("unk", U16), ("cell_x", U8), ("cell_y", U8), ("unk2", U32)),
        [2] = Struct(("unk", U16), ("unk1", I16), ("unk2", I16), ("unk3", U32)),
        [3] = Struct(("unk", U32)),
        [InitialTypeMoved] = Struct(("cell", Ref), ("pos", Floats(3)), ("rot", Floats(3))),
        [InitialTypeCreated] = Struct(
            ("cell", Ref), ("pos", Floats(3)), ("rot", Floats(3)), ("unk", U8), ("base_object", Ref)),
        [InitialTypePromoted] = Struct(
            ("cell", Ref), ("pos", Floats(3)), ("rot", Floats(3)), ("starting_cell", Ref),
            ("unk1", I16), ("unk2", I16)),
    };

    /// <summary>Read the "Initial data" part for initial type <paramref name="itype"/>.</summary>
    public static Record ReadInitialData(Reader r, int itype, DecodeContext ctx)
    {
        var record = new Record { ["initial_type"] = (long)itype };
        InitialLayouts[itype].ReadInto(r, ctx, record);
        return record;
    }

    /// <summary>
    /// UESP "Inventory": vsval count; item[count], each: item refId; item count sint32 (&lt;= 0 can
    /// be a change against the base container); extra count vsval; Extra data[extra count] (one
    /// list per stack).
    /// </summary>
    public static object? ReadInventory(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(ctx);
        var n = r.Count(r.VsVal(), 8, "inventory");
        var items = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            var item = ctx.RefId(r);
            var count = r.Int32();
            var stacks = new List<object?>();
            var ns = r.Count(r.VsVal(), 1, "extra datas");
            for (long s = 0; s < ns; s++)
            {
                stacks.Add(ExtraData.Read(r, ctx));
            }

            items.Add(new Record { ["item"] = item, ["item_count"] = (long)count, ["extra_datas"] = stacks });
        }

        return items;
    }

    /// <summary>End a body: throw on leftover bytes if strict, else keep them as "unparsed".</summary>
    private static Record Finish(Reader r, Record record, bool strict)
    {
        if (!r.AtEnd)
        {
            if (strict)
            {
                r.ExpectEnd();
            }

            record["unparsed"] = r.Bytes(r.Remaining);
        }

        return record;
    }

    private static readonly FlaggedParts Havok = new((CHANGE_REFR_HAVOK_MOVE, Struct(("havok", Func(ExtraData.ReadVsBytes)))));

    private static FlaggedParts ReferenceParts(uint extraFlags) => new(
        (CHANGE_FORM_FLAGS, Struct(("flags", Npc.ChangeFormFlagsPart))),
        (CHANGE_REFR_BASEOBJECT, Struct(("base_object", Ref))),
        (CHANGE_REFR_SCALE, Struct(("scale", F32))),
        (extraFlags, Struct(("extra_data", Func(ExtraData.Read)))),
        (CHANGE_REFR_INVENTORY | CHANGE_REFR_LEVELED_INVENTORY, Struct(("inventory", Func(ReadInventory)))),
        (CHANGE_REFR_ANIMATION, Struct(("animation", Func(ExtraData.ReadVsBytes)))));

    public static readonly FlaggedParts RefrParts = Havok + ReferenceParts(RefrExtraFlags);

    public static readonly FlaggedParts AchrPartsAfterUnknowns = ReferenceParts(AchrExtraFlags);

    /// <summary>UESP REFR Changeform "Explosion" (see <see cref="DecodeRefr"/> for when it is read).</summary>
    public static readonly StructLayout Explosion = Struct(
        ("unks", Floats(4)),
        ("unk1", Fixed(2, U32)),
        ("unks2", Floats(2)),
        ("unks3", Floats(3)),
        ("unks4", Floats(3)),
        ("unk5", F32),
        ("refs", Fixed(4, Ref)),
        ("unk6", F32),
        ("unk7", U32),
        ("flag", U8));
    //   followed by NonActorMagicCaster if flag != 0.

    /// <summary>Read the rest of <paramref name="r"/> as an Explosion if it fits exactly; else null, r unmoved.</summary>
    private static Record? TryExplosion(Reader r, DecodeContext ctx)
    {
        var t = r.Fork();
        Record record;
        try
        {
            record = Explosion.ReadStruct(t, ctx);
            if ((long)record["flag"]! != 0)
            {
                record["non_actor_magic_caster"] = ExtraData.NonActorMagicCaster.ReadStruct(t, ctx);
            }
        }
        catch (DecodeException)
        {
            return null;
        }

        if (!t.AtEnd)
        {
            return null;
        }

        r.Pos = t.Pos;
        return record;
    }

    /// <summary>Decode a UESP "REFR change form" body: initial data, then the REFR parts.</summary>
    /// <remarks>
    /// UESP also lists an Explosion part, present when the initial type is 5 and the base object is
    /// an EXPL. The save does not say which base objects are EXPL (that needs the plugin files), so
    /// it is recognised by fit: on a type-5 REFR with bytes left, the remainder is read as an
    /// Explosion and accepted only if it ends exactly at the end of the record.
    /// </remarks>
    public static Record DecodeRefr(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict = true)
    {
        ArgumentNullException.ThrowIfNull(r);
        var itype = InitialType(formId, flags);
        var record = new Record { ["initial"] = ReadInitialData(r, itype, ctx) };
        RefrParts.ReadInto(r, flags, ctx, record);
        if (!r.AtEnd && itype == InitialTypeCreated)
        {
            var explosion = TryExplosion(r, ctx);
            if (explosion is not null)
            {
                record["explosion"] = explosion;
            }
        }

        return Finish(r, record, strict);
    }

    /// <summary>
    /// Decode UESP "ACHR change form" up to its "TODO: Parse rest of ACHR form": initial data, the
    /// Havok part, two always-present fields (unknownInteger uint32, unknownData uint8[4]), then the
    /// reference parts. The reader is left at the first undocumented byte.
    /// </summary>
    public static Record DecodeAchrDocumented(Reader r, uint formId, uint flags, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        var record = new Record { ["initial"] = ReadInitialData(r, InitialType(formId, flags), ctx) };
        Havok.ReadInto(r, flags, ctx, record);
        record["unknown_integer"] = (long)r.UInt32();
        record["unknown_data"] = r.Bytes(4);
        AchrPartsAfterUnknowns.ReadInto(r, flags, ctx, record);
        return record;
    }

    /// <summary>Decode an NPC_ change form body and check it ends where the data does.</summary>
    public static Record DecodeNpc(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict = true)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Finish(r, Npc.DecodeBody(r, flags, ctx), strict);
    }

    /// <summary>QuestRunDataItem: unk uint32; flag uint8; refs refID[1 if flag == 0 else 5].</summary>
    private static object? QuestRunDataItem(Reader r, DecodeContext ctx)
    {
        var unk = r.UInt32();
        var flag = r.UInt8();
        var refs = new List<object?>();
        for (var i = 0; i < (flag == 0 ? 1 : 5); i++)
        {
            refs.Add(ctx.RefId(r));
        }

        return new Record { ["unk"] = (long)unk, ["flag"] = (long)flag, ["refs"] = refs };
    }

    /// <summary>
    /// QuestRunDataItem3Data: type uint32; unk: RefID for types 1, 2, 4, uint32 for 3. Type 0 is not
    /// in UESP's list; reading it as a RefID is INFERRED (with it every QUST change form in the 27 Nov
    /// saves decodes to its last byte). Other types throw.
    /// </summary>
    private static object? QuestRunDataItem3Data(Reader r, DecodeContext ctx)
    {
        var type = r.UInt32();
        return type switch
        {
            0 or 1 or 2 or 4 => new Record { ["type"] = (long)type, ["unk"] = ctx.RefId(r) },
            3 => new Record { ["type"] = (long)type, ["unk"] = (long)r.UInt32() },
            _ => throw r.Fail(string.Create(
                CultureInfo.InvariantCulture, $"QuestRunDataItem3Data type {type} is undocumented")),
        };
    }

    private static readonly StructLayout QuestRunDataLayout = Struct(
        ("unk", U8),
        ("quest_run_data_item", U32Array(Func(QuestRunDataItem))),
        ("quest_run_data_item2", U32Array(Struct(("unk", U32), ("ref", Ref)))),
        ("flag", U8));

    private static readonly StructLayout QuestRunDataItem3 = Struct(
        ("unk1", U32),
        ("unk2", F32),
        ("quest_run_data_item3_data", U32Array(Func(QuestRunDataItem3Data))));

    /// <summary>
    /// QuestRunData: unk uint8; count uint32; QuestRunDataItem[count]; count2 uint32;
    /// QuestRunDataItem2[count2]; flag uint8; QuestRunDataItem3 if flag != 0.
    /// </summary>
    private static object? QuestRunData(Reader r, DecodeContext ctx)
    {
        var record = QuestRunDataLayout.ReadStruct(r, ctx);
        if ((long)record["flag"]! != 0)
        {
            record["quest_run_data_item3"] = QuestRunDataItem3.ReadStruct(r, ctx);
        }

        return record;
    }

    private static readonly StructLayout QuestInstanceData = Struct(
        ("unk", U32),
        ("refs", VsArray(Struct(("unk", U32), ("ref", Ref)))), // UESP: count, struct[count]
        ("refs2", VsArray(Struct(("ref", Ref), ("unk", U32)))), // UESP: count2, struct[count2]
        ("unk2", U16), // UESP: unk (second of that name)
        ("unk3", U8)); // UESP: unk2

    private static readonly StructLayout QuestInstances = Struct(
        ("unk", U32),
        ("quest_instance_data", VsArray(QuestInstanceData)));

    /// <summary>
    /// UESP "Save File Format/QUST Changeform": all parts, in stored order. CHANGE_QUEST_SCRIPT has
    /// no data of its own here.
    /// </summary>
    public static readonly FlaggedParts QustParts = new(
        (CHANGE_FORM_FLAGS, Struct(("flags", Npc.ChangeFormFlagsPart))),
        (CHANGE_QUEST_FLAGS, Struct(("quest_flags", U16))),
        (CHANGE_QUEST_SCRIPT_DELAY, Struct(("script_delay", F32))),
        (CHANGE_QUEST_STAGES, Struct(("quest_stages", VsArray(Struct(("stage", I16), ("stage_status_bool", U8)))))),
        (CHANGE_QUEST_OBJECTIVES, Struct(("quest_objectives", VsArray(Struct(("unk", U32), ("unk2", U32)))))),
        (CHANGE_QUEST_RUNDATA, Struct(("quest_run_data", Func(QuestRunData)))),
        (CHANGE_QUEST_INSTANCES, Struct(("quest_instances", QuestInstances))),
        (CHANGE_QUEST_ALREADY_RUN, Struct(("unk", U8))));

    /// <summary>Decode a UESP "QUST change form" body.</summary>
    public static Record DecodeQust(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict = true)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Finish(r, QustParts.Read(r, flags, ctx), strict);
    }

    /// <summary>UESP "FLST change form": CHANGE_FORM_LIST_ADDED_FORM adds uint32 count, refId[count].</summary>
    public static readonly FlaggedParts FlstParts = new(
        (CHANGE_FORM_FLAGS, Struct(("flags", Npc.ChangeFormFlagsPart))),
        (CHANGE_FORM_LIST_ADDED_FORM, Struct(("forms", U32Array(Ref)))));

    /// <summary>Decode a UESP "FLST change form" body.</summary>
    public static Record DecodeFlst(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict = true)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Finish(r, FlstParts.Read(r, flags, ctx), strict);
    }
}

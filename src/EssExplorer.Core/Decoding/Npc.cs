using static EssExplorer.Core.Decoding.ChangeFlags;
using static EssExplorer.Core.Decoding.L;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// NPC_ (actor base) change form body (UESP "Skyrim Mod:NPC ChangeForm"). Kept apart from
/// <see cref="ChangeForms"/> because extra data type 45 (LeveledCreature) embeds an NPC_ body.
/// </summary>
public static class Npc
{
    /// <summary>UESP "Change form flags" part (CHANGE_FORM_FLAGS), shared by every change form type.</summary>
    public static readonly StructLayout ChangeFormFlagsPart = Struct(("flag", U32), ("unknown", U16));

    /// <summary>
    /// UESP "NPC face" and its "FaceData": unk1 uint8 (0 = nothing follows); hairColor refID;
    /// skinTone uint32 (kept as 4 bytes, RGBA); skin refID; headParts vsval count, refID[count];
    /// unk2 uint8 (0 = no FaceData); FaceData: uint32 count, float32[count] morphs; uint32 count2,
    /// int32[count2] presets.
    /// </summary>
    private static object? ReadNpcFace(Reader r, DecodeContext ctx)
    {
        var unk1 = r.UInt8();
        var face = new Record { ["unk1"] = (long)unk1 };
        if (unk1 == 0)
        {
            return face;
        }

        face["hair_color"] = ctx.RefId(r);
        face["skin_tone"] = r.Bytes(4);
        face["skin"] = ctx.RefId(r);
        var n = r.Count(r.VsVal(), 3, "head parts");
        var parts = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            parts.Add(ctx.RefId(r));
        }

        face["head_parts"] = parts;
        var unk2 = r.UInt8();
        face["unk2"] = (long)unk2;
        if (unk2 != 0)
        {
            face["face_morphs"] = r.Floats(r.Count(r.UInt32(), 4, "face morphs"));
            var np = r.Count(r.UInt32(), 4, "face presets");
            var presets = new List<object?>();
            for (long i = 0; i < np; i++)
            {
                presets.Add((long)r.Int32());
            }

            face["face_part_presets"] = presets;
        }

        return face;
    }

    /// <summary>
    /// UESP "NPC_ change form": parts in stored order. ACBS, AIDT and DNAM are kept as bytes:
    /// their layout is that of the plugin record subfields of the same name.
    /// </summary>
    public static readonly FlaggedParts NpcParts = new(
        (CHANGE_FORM_FLAGS, Struct(("flags", ChangeFormFlagsPart))),
        (CHANGE_ACTOR_BASE_DATA, Struct(("acbs", Bytes(24)))),
        (CHANGE_ACTOR_BASE_FACTIONS, Struct(("factions", VsArray(Struct(("faction_id", Ref), ("rank", I8)))))),
        (CHANGE_ACTOR_BASE_SPELLLIST, Struct(
            ("spells", VsArray(Ref)),
            ("leveledspells", VsArray(Ref)),
            ("shouts", VsArray(Ref)))),
        (CHANGE_ACTOR_BASE_AIDATA, Struct(("aidt", Bytes(20)))),
        (CHANGE_ACTOR_BASE_FULLNAME, Struct(("name", WStr))),
        (CHANGE_NPC_SKILLS, Struct(("dnam", Bytes(52)))),
        (CHANGE_NPC_CLASS, Struct(("class", Ref))),
        (CHANGE_NPC_RACE, Struct(("race", Ref), ("old_race", Ref))),
        (CHANGE_NPC_FACE, Struct(("face", Func(ReadNpcFace)))),
        (CHANGE_NPC_GENDER, Struct(("gender", U8))),
        (CHANGE_NPC_DEFAULT_OUTFIT, Struct(("def_outfit", Ref))),
        (CHANGE_NPC_SLEEP_OUTFIT, Struct(("sleep_outfit", Ref))));

    /// <summary>Decode an NPC_ change form body. Does not check for trailing bytes; the caller does.</summary>
    public static Record DecodeBody(Reader r, uint flags, DecodeContext ctx) => NpcParts.Read(r, flags, ctx);
}

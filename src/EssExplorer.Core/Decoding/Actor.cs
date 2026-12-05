using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// ACHR (actor reference) change forms: the documented part (UESP "ACHR change form"), then the
/// actor's runtime state, which neither UESP nor ReSaver documents.
/// </summary>
/// <remarks>
/// What this adds beyond the documented part is INFERRED from this playthrough's saves:
/// <list type="bullet">
/// <item><b>sequential</b>: read in order from the end of the documented part, every count and
/// boundary checked.</item>
/// <item><b>located</b>: the start is found by searching the undocumented bytes for a position where
/// the whole structure decodes and passes strict checks; exactly one such position must exist,
/// otherwise <see cref="LocateException"/> is thrown.</item>
/// </list>
/// Actor value indices are the engine's ActorValue enum (6-23 the skills, 24 Health, 25 Magicka, …).
/// </remarks>
public static class Actor
{
    private const int MaxActorValue = 0xFF;
    private const int ProcessHeadKind = 1;
    private const int BaseValuesMin = 20;
    private const int BaseValuesMax = 200;
    private const int FirstBaseValueMax = 5;
    private const int ModifiersMax = 200;
    private const int SpellsMin = 1;
    private const int SpellsMax = 2000;
    private const int PerksMin = 3; // short lists match by chance
    private const int PerksMax = 300;

    /// <summary>
    /// Decode an ACHR change form. Only the player's tail is decoded: other actors' AI process
    /// data is kept as bytes. <paramref name="strict"/> is accepted for a uniform signature.
    /// </summary>
    public static Record DecodeAchr(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict = true)
    {
        ArgumentNullException.ThrowIfNull(r);
        var record = ChangeForms.DecodeAchrDocumented(r, formId, flags, ctx);
        var rest = r.Sub(r.Remaining, $"ACHR {new FormId(formId)} undocumented tail");
        if (formId == RefIdResolver.PlayerRef)
        {
            record["inferred"] = DecodePlayerTail(rest, ctx);
        }
        else
        {
            record["undocumented"] = rest.Bytes(rest.Remaining);
        }

        return record;
    }

    /// <summary>
    /// As <see cref="DecodeAchr"/>, but a failure in the player's INFERRED tail does not fail the
    /// form: the tail is kept as "undocumented" bytes and the error under "inferred_error". The
    /// documented part (inventory, extra data) must still decode. For display, where a save whose
    /// player state is laid out differently should still show what is known.
    /// </summary>
    public static Record DecodeAchrLenient(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict = true)
    {
        ArgumentNullException.ThrowIfNull(r);
        var record = ChangeForms.DecodeAchrDocumented(r, formId, flags, ctx);
        var rest = r.Sub(r.Remaining, $"ACHR {new FormId(formId)} undocumented tail");
        if (formId == RefIdResolver.PlayerRef)
        {
            try
            {
                record["inferred"] = DecodePlayerTail(rest.Fork(), ctx);
                return record;
            }
            catch (DecodeException e)
            {
                record["inferred_error"] = e.Message;
            }
        }

        record["undocumented"] = rest.Bytes(rest.Remaining);
        return record;
    }

    /// <summary>
    /// INFERRED: uint32 count; count x {uint32 actorValue; float32 value; uint8 unknown}.
    /// </summary>
    public static List<object?> ReadActorValueList9(Reader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var n = r.Count(r.UInt32(), 9, "actor value list");
        var list = new List<object?>();
        for (long i = 0; i < n; i++)
        {
            var av = r.UInt32();
            var value = r.Float32();
            var unk = r.UInt8();
            if (av > MaxActorValue)
            {
                throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"actor value index {av} out of range"));
            }

            list.Add(new Record { ["actor_value"] = (long)av, ["value"] = value, ["unknown"] = (long)unk });
        }

        return list;
    }

    /// <summary>
    /// INFERRED, sequential: float32 unknown (close to GameDaysPassed); uint32 unknown; uint8 kind
    /// (1); uint8[48] unknown; actor value list 1 (player: current values); actor value list 2
    /// (player: base + permanent modifiers).
    /// </summary>
    public static Record ReadProcessHead(Reader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var unknownFloat = r.Float32();
        var unknownUInt32 = r.UInt32();
        var kind = r.UInt8();
        if (kind != ProcessHeadKind)
        {
            throw r.Fail(string.Create(
                CultureInfo.InvariantCulture, $"process head kind {kind} (only kind 1 is understood)"));
        }

        return new Record
        {
            ["unknown_float"] = unknownFloat,
            ["unknown_uint32"] = (long)unknownUInt32,
            ["kind"] = (long)kind,
            ["unknown_bytes"] = r.Bytes(48),
            ["actor_values_1"] = ReadActorValueList9(r),
            ["actor_values_2"] = ReadActorValueList9(r),
        };
    }

    /// <summary>A trial decoder for <see cref="Locate"/>: (decoded, end position) or null.</summary>
    internal delegate (Record Decoded, int End)? TryAt(byte[] data, int end, int pos, DecodeContext ctx);

    /// <summary>
    /// Try the base actor values, modifiers and spell list at <paramref name="p"/>. All INFERRED:
    /// base values: vsval n; {uint32 av; float32}, indices strictly rising;
    /// modifiers: vsval m; {int32 av (sign-extended byte); float32[3]};
    /// spells: uint32 k; RefID[k] (each must resolve).
    /// </summary>
    internal static (Record Decoded, int End)? TryActorValueTables(byte[] d, int end, int p, DecodeContext ctx)
    {
        // Called at every position of the tail, so it checks lengths up front and uses the Try
        // reads rather than letting a read throw: exceptions made this scan most of a save's load
        // time. The catch is a backstop and does not change which positions match.
        var r = new Reader(d, p, end);
        try
        {
            if (!r.TryVsVal(out var n) || n is < BaseValuesMin or > BaseValuesMax || r.Remaining < 8L * n)
            {
                return null;
            }

            var @base = new List<object?>();
            long last = -1;
            for (var i = 0; i < n; i++)
            {
                long av = r.UInt32();
                var value = r.Float32();
                if (av <= last || av > MaxActorValue || double.IsNaN(value))
                {
                    return null;
                }

                if (@base.Count == 0 && av > FirstBaseValueMax)
                {
                    return null;
                }

                @base.Add(new Record { ["actor_value"] = av, ["value"] = value });
                last = av;
            }

            if (!r.TryVsVal(out var m) || m > ModifiersMax || r.Remaining < 16L * m)
            {
                return null;
            }

            var mods = new List<object?>();
            for (var i = 0; i < m; i++)
            {
                var av = r.Int32();
                if (av is < sbyte.MinValue or > sbyte.MaxValue)
                {
                    return null;
                }

                // index is a signed byte widened to int32: -124 means 132
                mods.Add(new Record { ["actor_value"] = (long)(av & 0xFF), ["values"] = r.Floats(3) });
            }

            if (r.Remaining < 4)
            {
                return null;
            }

            long k = r.UInt32();
            if (k is < SpellsMin or > SpellsMax || 3 * k > r.Remaining)
            {
                return null;
            }

            var spells = new List<object?>((int)k);
            for (var i = 0; i < k; i++)
            {
                if (!ctx.TryRefId(r, out var spell))
                {
                    return null;
                }

                spells.Add(spell);
            }

            return (new Record
            {
                ["base_actor_values"] = @base,
                ["actor_value_modifiers"] = mods,
                ["spells"] = spells,
            }, r.Pos);
        }
        catch (DecodeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Try the perk lists at <paramref name="p"/>. INFERRED: perks: vsval n; {RefID perk; uint8 rank
    /// 1-5}; perk_list_2: vsval m; RefID[m], every one also in perks.
    /// </summary>
    internal static (Record Decoded, int End)? TryPerks(byte[] d, int end, int p, DecodeContext ctx)
    {
        var r = new Reader(d, p, end); // see TryActorValueTables on the Try reads
        try
        {
            if (!r.TryVsVal(out var n) || n is < PerksMin or > PerksMax || r.Remaining < 4L * n)
            {
                return null;
            }

            var perks = new List<object?>();
            var known = new HashSet<FormId>();
            for (var i = 0; i < n; i++)
            {
                if (!ctx.TryRefId(r, out var perk))
                {
                    return null;
                }

                var rank = r.UInt8();
                if (perk.IsNull || rank is < 1 or > 5)
                {
                    return null;
                }

                perks.Add(new Record { ["perk"] = perk, ["rank"] = (long)rank });
                known.Add(perk);
            }

            if (!r.TryVsVal(out var m) || m < 1 || m > n || r.Remaining < 3L * m)
            {
                return null;
            }

            var second = new List<object?>(m);
            for (var i = 0; i < m; i++)
            {
                if (!ctx.TryRefId(r, out var id) || !known.Contains(id))
                {
                    return null;
                }

                second.Add(id);
            }

            return (new Record { ["perks"] = perks, ["perk_list_2"] = second }, r.Pos);
        }
        catch (DecodeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Find the one position in <c>d[start..end]</c> where <paramref name="tryAt"/> succeeds. Throws
    /// <see cref="LocateException"/> if there is none or more than one (the scan stops at the second).
    /// </summary>
    internal static (int At, Record Decoded, int End) Locate(
        byte[] d, int start, int end, TryAt tryAt, DecodeContext ctx, string what)
    {
        (int, Record, int)? hit = null;
        var hits = 0;
        for (var p = start; p < end; p++)
        {
            var got = tryAt(d, end, p, ctx);
            if (got is { } g)
            {
                hits++;
                if (hits > 1)
                {
                    break;
                }

                hit = (p, g.Decoded, g.End);
            }
        }

        if (hits != 1)
        {
            var found = hits == 0 ? "none" : "more than one";
            throw new LocateException(
                $"{what}: expected exactly one match in the player's undocumented tail, found {found}");
        }

        return hit!.Value;
    }

    /// <summary>
    /// Decode the player's undocumented tail: the sequential head, then located structures. Byte
    /// ranges between them stay undecoded; their [start, end) offsets relative to the start of the
    /// tail are reported under "spans".
    /// </summary>
    public static Record DecodePlayerTail(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        var t0 = r.Pos;
        var record = new Record { ["process_head"] = ReadProcessHead(r) };
        var d = r.Data;
        var end = r.End;
        var headEnd = r.Pos;

        var (avAt, avs, avEnd) = Locate(d, headEnd, end, TryActorValueTables, ctx, "actor value tables");
        var (perkAt, perks, perkEnd) = Locate(d, avEnd, end, TryPerks, ctx, "perks");
        record.Update(avs);
        record.Update(perks);
        var spans = new (string, int, int)[]
        {
            ("process_head", t0, headEnd),
            ("undecoded_1", headEnd, avAt),
            ("actor_value_tables", avAt, avEnd),
            ("undecoded_2", avEnd, perkAt),
            ("perks", perkAt, perkEnd),
            ("undecoded_3", perkEnd, end),
        };
        var spanRecord = new Record();
        foreach (var (name, a, b) in spans)
        {
            spanRecord[name] = new List<object?> { (long)(a - t0), (long)(b - t0) };
        }

        record["spans"] = spanRecord;
        return record;
    }
}

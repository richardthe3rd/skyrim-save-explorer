using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>Whole-save decoding into plain data. Form IDs are <see cref="FormId"/>; no names here.</summary>
public static class SaveDecoder
{
    private delegate Record ChangeFormDecoder(Reader r, uint formId, uint flags, DecodeContext ctx, bool strict);

    /// <summary>Change form types with a body decoder. Every other type is returned as raw bytes.</summary>
    private static readonly Dictionary<string, ChangeFormDecoder> Decoders = new(StringComparer.Ordinal)
    {
        ["REFR"] = ChangeForms.DecodeRefr,
        ["ACHR"] = Actor.DecodeAchr,
        ["NPC_"] = ChangeForms.DecodeNpc,
        ["QUST"] = ChangeForms.DecodeQust,
        ["FLST"] = ChangeForms.DecodeFlst,
    };

    /// <summary>Change form types that have a body decoder.</summary>
    public static IReadOnlyCollection<string> DecodedTypes => Decoders.Keys;

    /// <summary>
    /// Decode a change form's body by its type; types without a decoder give {"raw": bytes}. With
    /// <paramref name="strict"/>, bytes left after a documented layout throw; otherwise they are kept
    /// as "unparsed".
    /// </summary>
    public static Record DecodeChangeForm(ChangeForm cf, DecodeContext ctx, bool strict = true)
        => DecodeChangeForm(cf, ctx, strict, lenientPlayerTail: false);

    private static Record DecodeChangeForm(ChangeForm cf, DecodeContext ctx, bool strict, bool lenientPlayerTail)
    {
        ArgumentNullException.ThrowIfNull(cf);
        var sig = cf.Type;
        if (lenientPlayerTail && sig == "ACHR")
        {
            var achr = new Reader(cf.Data, context: $"{sig} change form {new FormId(cf.FormId)}");
            return Actor.DecodeAchrLenient(achr, cf.FormId, cf.ChangeFlags, ctx, strict);
        }

        if (!Decoders.TryGetValue(sig, out var decoder))
        {
            return new Record { ["raw"] = cf.Data };
        }

        var r = new Reader(cf.Data, context: $"{sig} change form {new FormId(cf.FormId)}");
        return decoder(r, cf.FormId, cf.ChangeFlags, ctx, strict);
    }

    /// <summary>The file header as a record, with the save time also as ISO 8601 UTC.</summary>
    public static Record HeaderRecord(SaveFile save)
    {
        ArgumentNullException.ThrowIfNull(save);
        var h = save.Header;
        return new Record
        {
            ["version"] = (long)h.Version,
            ["save_number"] = (long)h.SaveNumber,
            ["player_name"] = h.PlayerName,
            ["player_level"] = (long)h.PlayerLevel,
            ["player_location"] = h.PlayerLocation,
            ["game_date"] = h.GameDate,
            ["player_race_editor_id"] = h.PlayerRaceEditorId,
            ["player_sex"] = (long)h.PlayerSex,
            ["player_cur_exp"] = h.PlayerCurExp,
            ["player_lvl_up_exp"] = h.PlayerLvlUpExp,
            ["filetime"] = h.Filetime,
            ["saved_at_utc"] = IsoFormat(h.SavedAt()),
            ["shot_width"] = (long)h.ShotWidth,
            ["shot_height"] = (long)h.ShotHeight,
            ["compression_type"] = (long)h.CompressionType,
        };
    }

    /// <summary>Python's datetime.isoformat() for a UTC time: microseconds only when non-zero.</summary>
    internal static string IsoFormat(DateTime utc)
    {
        var micro = utc.Ticks % TimeSpan.TicksPerSecond / 10;
        var main = utc.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        return micro == 0
            ? main + "+00:00"
            : main + "." + micro.ToString("D6", CultureInfo.InvariantCulture) + "+00:00";
    }

    /// <summary>A change form's header fields and its decoded body (under "data").</summary>
    public static Record ChangeFormRecord(ChangeForm cf, DecodeContext ctx, bool strict = true)
        => ChangeFormRecord(cf, ctx, strict, lenientPlayerTail: false);

    private static Record ChangeFormRecord(ChangeForm cf, DecodeContext ctx, bool strict, bool lenientPlayerTail)
    {
        ArgumentNullException.ThrowIfNull(cf);
        return new Record
        {
            ["form_id"] = new FormId(cf.FormId),
            ["type"] = cf.Type,
            ["change_flags"] = (long)cf.ChangeFlags,
            ["version"] = (long)cf.Version,
            ["length"] = (long)cf.Data.Length,
            ["data"] = DecodeChangeForm(cf, ctx, strict, lenientPlayerTail),
        };
    }

    private static Record GlobalDataRecord(SaveFile save, DecodeContext ctx, bool includeRaw)
    {
        var record = new Record();
        foreach (var (type, g) in save.GlobalData.OrderBy(kv => kv.Key))
        {
            var entry = new Record
            {
                ["name"] = GlobalData.TypeNames.TryGetValue(type, out var n) ? n : "?",
                ["length"] = (long)g.Data.Length,
            };
            var decoded = GlobalData.Decode(type, g.Data, ctx);
            if (decoded is not null)
            {
                entry["decoded"] = decoded;
            }
            else if (includeRaw)
            {
                entry["raw"] = g.Data;
            }

            record[type.ToString(CultureInfo.InvariantCulture)] = entry;
        }

        return record;
    }

    private static Record FileLocationTableRecord(FileLocationTable t) => new()
    {
        ["form_id_array_count_offset"] = (long)t.FormIdArrayCountOffset,
        ["unknown_table3_offset"] = (long)t.UnknownTable3Offset,
        ["global_data_table1_offset"] = (long)t.GlobalDataTable1Offset,
        ["global_data_table2_offset"] = (long)t.GlobalDataTable2Offset,
        ["change_forms_offset"] = (long)t.ChangeFormsOffset,
        ["global_data_table3_offset"] = (long)t.GlobalDataTable3Offset,
        ["global_data_table1_count"] = (long)t.GlobalDataTable1Count,
        ["global_data_table2_count"] = (long)t.GlobalDataTable2Count,
        ["global_data_table3_count"] = (long)t.GlobalDataTable3Count,
        ["change_form_count"] = (long)t.ChangeFormCount,
    };

    /// <summary>
    /// Decode a save. Change forms: the player (ACHR 00000014 and NPC_ 00000007) always; others only
    /// if their type is in <paramref name="types"/> or their form ID in <paramref name="formIds"/>. A
    /// failure in the player's forms throws; a failure in any other form is recorded on that form as
    /// "error" and counted in "decode_errors", so a bulk dump still completes but nothing is hidden.
    /// With <paramref name="lenientPlayerTail"/>, a failure in the player's INFERRED state is recorded
    /// on the player as "inferred_error" instead (see <see cref="Actor.DecodeAchrLenient"/>).
    /// </summary>
    public static Record Decode(
        SaveFile save,
        IReadOnlySet<string>? types = null,
        IReadOnlySet<uint>? formIds = null,
        bool includeRawGlobalData = false,
        bool lenientPlayerTail = false)
    {
        ArgumentNullException.ThrowIfNull(save);
        var ctx = new DecodeContext(save.Resolver);
        var counts = new Record();
        foreach (var cf in save.ChangeForms)
        {
            counts[cf.Type] = (counts.TryGetValue(cf.Type, out var c) ? (long)c! : 0L) + 1;
        }

        var record = new Record
        {
            ["header"] = HeaderRecord(save),
            ["form_version"] = (long)save.FormVersion,
            ["plugins"] = save.Plugins.Cast<object?>().ToList(),
            ["light_plugins"] = save.LightPlugins.Cast<object?>().ToList(),
            ["file_location_table"] = FileLocationTableRecord(save.FileLocationTable),
            ["form_id_array_count"] = (long)save.FormIdArray.Count,
            ["visited_worldspace_array"] = save.VisitedWorldspaceArray.Select(x => (object?)new FormId(x)).ToList(),
            ["unknown3_table"] = save.Unknown3Table.Cast<object?>().ToList(),
            ["global_data"] = GlobalDataRecord(save, ctx, includeRawGlobalData),
            ["change_form_counts"] = counts,
        };

        var player = save.ChangeForm(RefIdResolver.PlayerRef, ChangeFlags.TypeCodes["ACHR"])
            ?? throw new DecodeException("no player ACHR (00000014) change form");
        var playerBase = save.ChangeForm(RefIdResolver.PlayerBase, ChangeFlags.TypeCodes["NPC_"]);
        record["player"] = ChangeFormRecord(player, ctx, strict: true, lenientPlayerTail);
        record["player_base"] = playerBase is null ? null : ChangeFormRecord(playerBase, ctx);

        var selected = new List<object?>();
        var errors = new Record();
        foreach (var cf in save.ChangeForms)
        {
            if (ReferenceEquals(cf, player) || ReferenceEquals(cf, playerBase))
            {
                continue;
            }

            var sig = cf.Type;
            if (!(types?.Contains(sig) ?? false) && !(formIds?.Contains(cf.FormId) ?? false))
            {
                continue;
            }

            try
            {
                selected.Add(ChangeFormRecord(cf, ctx));
            }
            catch (DecodeException e)
            {
                errors[sig] = (errors.TryGetValue(sig, out var c) ? (long)c! : 0L) + 1;
                selected.Add(new Record
                {
                    ["form_id"] = new FormId(cf.FormId),
                    ["type"] = sig,
                    ["change_flags"] = (long)cf.ChangeFlags,
                    ["error"] = e.Message,
                    ["raw"] = cf.Data,
                });
            }
        }

        record["change_forms"] = selected;
        record["decode_errors"] = errors;
        return record;
    }
}

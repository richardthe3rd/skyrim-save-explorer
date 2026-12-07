using System.Globalization;
using System.Text.RegularExpressions;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.GameData;

/// <summary>
/// Names from the game's plugins, for one load order (a save's plugin lists). A plugin's form IDs
/// are rewritten into load-order IDs: the top byte picks a master from the plugin's header (or the
/// plugin itself), and that master's place in the load order replaces it. A full plugin at index i
/// gives <c>ii______</c>; a light plugin at index j gives <c>FEjjj___</c> with the low 12 bits.
/// A later plugin's name for the same form wins, as in the game.
/// </summary>
public sealed partial class PluginFormNames : IFormNames, IQuestObjectives, IMapMarkers, IItemInfo, IIngredientEffects
{
    private readonly Dictionary<uint, uint[]> effects = [];
    private readonly Dictionary<uint, ItemInfo> items = [];
    private readonly Dictionary<uint, (uint World, double X, double Y)> markers = [];
    private readonly Dictionary<uint, uint> locationMarkers = [];
    private readonly Dictionary<uint, string> names = [];
    private readonly Dictionary<uint, Dictionary<int, string>> objectives = [];
    private readonly List<string> problems = [];
    private readonly List<PluginStatus> plugins = [];
    private readonly Dictionary<uint, UnnamedRecord> unnamed = [];

    private PluginFormNames()
    {
    }

    public int Count => names.Count;

    /// <summary>Plugins that were missing or could not be read, and strings files that were missing or unreadable, with the reason.</summary>
    public IReadOnlyList<string> Problems => problems;

    /// <summary>Each plugin of the load order, in the order read, with what came of reading it.</summary>
    public IReadOnlyList<PluginStatus> Plugins => plugins;

    /// <summary>
    /// A record the plugins hold but give no name (no FULL field, or a string ID the strings files do
    /// not hold); null if the form has a name or is not among the records read. For diagnostics.
    /// </summary>
    public UnnamedRecord? Unnamed(uint formId) =>
        !names.ContainsKey(formId) && unnamed.TryGetValue(formId, out var u) ? u : null;

    /// <summary>Marks a name that is a record's editor ID, shown because the record has no name.</summary>
    public const string EditorIdSuffix = " (editor ID)";

    /// <summary>
    /// Whether a shown name is an editor ID put in for a missing name (see <see cref="EditorIds"/>):
    /// the whole name, perhaps with a perk's rank after it ("ModPerk (editor ID) r2"). A label that
    /// only ends in one, such as a player-made potion's list of effects, is not. Heuristic: editor IDs
    /// hold no spaces, so a name with a space before the suffix is taken to be a label.
    /// </summary>
    public static bool IsEditorIdName(string? name) => name is not null && EditorIdName().IsMatch(name);

    [GeneratedRegex(@"^\S+ \(editor ID\)( r\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex EditorIdName();

    /// <summary>
    /// The editor IDs of records the plugins hold without a name, as "Survival_PlayerTalkingQuest
    /// (editor ID)": a last resort behind every other names source, so a quest, faction, perk or spell
    /// the game never shows by name is not a bare form ID.
    /// </summary>
    public IFormNames EditorIds => new EditorIdNames(this);

    public string? Name(uint formId) => names.TryGetValue(formId, out var n) ? n : null;

    /// <summary>The number of item records read (see <see cref="PluginFile.ItemData"/>).</summary>
    public int ItemCount => items.Count;

    public ItemInfo? Item(uint formId) => items.TryGetValue(formId, out var i) ? i : null;

    /// <summary>The number of ingredients whose effects were read.</summary>
    public int IngredientCount => effects.Count;

    /// <summary>
    /// An ingredient's effect names in record order, from its EFID fields and the MGEF records' names; an effect whose
    /// MGEF has no name here is its form ID in hex. Null if the plugins hold no effects for the ingredient.
    /// </summary>
    public string[]? Effects(uint formId) => effects.TryGetValue(formId, out var e)
        ? [.. e.Select(m => Name(m) ?? m.ToString("X8", CultureInfo.InvariantCulture))]
        : null;

    /// <summary>Map markers placed in the plugins' worlds.</summary>
    public int MarkerCount => markers.Count;

    public (uint World, double X, double Y)? MarkerPosition(uint refId) => markers.TryGetValue(refId, out var m) ? m : null;

    public uint? LocationMarker(uint locationId) => locationMarkers.TryGetValue(locationId, out var r) ? r : null;

    /// <summary>Objective texts read, across all quests.</summary>
    public int ObjectiveCount => objectives.Values.Sum(q => q.Count);

    public string? Objective(uint questId, int index) =>
        objectives.TryGetValue(questId, out var quest) && quest.TryGetValue(index, out var t) ? t : null;

    /// <param name="plugins">Full plugins in load order (the save's plugin list).</param>
    /// <param name="lightPlugins">Light plugins in load order (the save's light plugin list).</param>
    /// <param name="files">The Data folder.</param>
    /// <param name="language">The strings files' language, as in <c>Skyrim_English.STRINGS</c>.</param>
    /// <param name="cache">
    /// Plugins already read from the same Data folder, for another load order: each plugin is read from
    /// <paramref name="files"/> only if the cache does not hold it. Null reads every plugin.
    /// </param>
    public static PluginFormNames Load(IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins, IDataFiles files, string language = "English", PluginCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(lightPlugins);
        ArgumentNullException.ThrowIfNull(files);
        var result = new PluginFormNames();
        var slots = new Dictionary<string, (bool Light, int Index)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < plugins.Count; i++)
        {
            slots.TryAdd(plugins[i], (false, i));
        }

        for (var j = 0; j < lightPlugins.Count; j++)
        {
            slots.TryAdd(lightPlugins[j], (true, j));
        }

        // Full plugins come before light ones here; a name both define is rare and either is right.
        foreach (var plugin in plugins.Concat(lightPlugins))
        {
            var (light, index) = slots[plugin];
            var read = cache is null ? PluginRead.From(plugin, files, language) : cache.GetOrRead(plugin, files, language);
            result.plugins.Add(result.Add(plugin, read, slots) with { Light = light, Index = index });
        }

        return result;
    }

    // Renumber one plugin's records for this load order and merge them over the plugins before it.
    private PluginStatus Add(string plugin, PluginRead read, Dictionary<string, (bool Light, int Index)> slots)
    {
        problems.AddRange(read.Problems);
        if (read.Header is not { } header)
        {
            return read.Status;
        }

        foreach (var (record, name, reason, texts) in read.Records)
        {
            if (LoadOrderId(record.FormId, header, plugin, slots) is not { } id)
            {
                continue;
            }

            if (name is not null)
            {
                names[id] = name;
            }
            else if (reason is not null)
            {
                unnamed[id] = new UnnamedRecord(record.Type, record.EditorId, plugin, reason);
            }

            if (record.Item is { } item)
            {
                items[id] = item; // a later plugin's override replaces it, as in the game
            }

            if (record.Type == "LCTN")
            {
                // A later plugin's location record replaces the whole record, marker included.
                if (record.LocationMarker is { } m && LoadOrderId(m, header, plugin, slots) is { } markerRef)
                {
                    locationMarkers[id] = markerRef;
                }
                else
                {
                    locationMarkers.Remove(id);
                }
            }

            if (record.Effects.Count > 0)
            {
                // An effect whose MGEF's owner is not loaded keeps its ID as written; it then shows as hex.
                effects[id] = [.. record.Effects.Select(e => LoadOrderId(e, header, plugin, slots) ?? e)];
            }

            if (record.Marker is { } marker)
            {
                // A later plugin's override moves the marker, as in the game.
                if (LoadOrderId(marker.World, header, plugin, slots) is { } world)
                {
                    markers[id] = (world, marker.X, marker.Y);
                }

                continue;
            }

            if (texts is not null)
            {
                // A later plugin's quest record replaces the whole quest, objectives included.
                objectives[id] = texts;
            }
        }

        return read.Status;
    }

    /// <summary>
    /// One plugin as read from the Data folder, before its form IDs are renumbered for a load order: its
    /// header (null if missing or unreadable), records with their names and objective text looked up in its
    /// strings files, the problems met, and its status (its place in the load order not yet set). It holds
    /// nothing that depends on the load order, so one read serves every save.
    /// </summary>
    internal sealed record PluginRead(PluginHeader? Header, IReadOnlyList<ResolvedRecord> Records, IReadOnlyList<string> Problems, PluginStatus Status)
    {
        public static PluginRead From(string plugin, IDataFiles files, string language)
        {
            try
            {
                return Read(plugin, files, language);
            }
            catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
            {
                return new PluginRead(null, [], [$"{plugin}: {e.Message}"],
                    new PluginStatus(plugin, false, 0, PluginReadResult.Failed, e.Message, 0, 0, false));
            }
        }

        private static PluginRead Read(string plugin, IDataFiles files, string language)
        {
            PluginHeader header;
            List<NamedRecord> records;
            using (var stream = files.Open(plugin))
            {
                if (stream is null)
                {
                    return new PluginRead(null, [], [$"{plugin}: not in the Data folder"],
                        new PluginStatus(plugin, false, 0, PluginReadResult.Missing, "not in the Data folder", 0, 0, false));
                }

                (header, records) = PluginFile.ReadNames(stream);
            }

            var problems = new List<string>();
            string? note = null;
            Dictionary<uint, string>? strings = null;
            Dictionary<uint, string>? dlStrings = null;
            if (header.IsLocalized)
            {
                var stringsFile = StringTable.FileName(plugin, language);
                try
                {
                    strings = ReadStrings(files, stringsFile, lengthPrefixed: false);
                    note = strings is null ? $"no {stringsFile}, so its names are not shown" : null;
                }
                catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
                {
                    // As for a missing file: the plugin's editor IDs, markers and objectives are still kept.
                    note = $"{stringsFile} could not be read, so its names are not shown: {e.Message}";
                }

                if (note is not null)
                {
                    problems.Add($"{plugin}: {note}");
                }
            }

            var named = 0;
            var resolved = new List<ResolvedRecord>(records.Count);
            foreach (var record in records)
            {
                var name = (record.Name ?? Lookup(strings, record.StringId)) is { Length: > 0 } n ? n : null;
                string? reason = null;
                if (name is not null)
                {
                    named++;
                }
                else if (record.Marker is null)
                {
                    reason = record.StringId == 0 ? "the record has no name (FULL) field"
                        : strings is null ? "its strings file is missing or unreadable"
                        : string.Create(CultureInfo.InvariantCulture, $"name string {record.StringId:X8} is not in its strings file");
                }

                Dictionary<int, string>? texts = null;
                if (record.Type == "QUST" && record.Marker is null)
                {
                    texts = [];
                    foreach (var objective in record.Objectives)
                    {
                        // Which strings file holds objective text is not confirmed (UESP lists general
                        // strings in .STRINGS and journal text in .DLSTRINGS), so look in both.
                        var text = objective.Text ?? Lookup(strings, objective.StringId)
                            ?? (objective.StringId == 0 || !header.IsLocalized ? null
                                : Lookup(dlStrings ??= ReadDlStrings(plugin, files, language, problems), objective.StringId));
                        if (!string.IsNullOrEmpty(text))
                        {
                            // The index need not be unique in a record (UESP); the first text is kept.
                            texts.TryAdd(objective.Index, text);
                        }
                    }
                }

                resolved.Add(new ResolvedRecord(record, name, reason, texts));
            }

            return new PluginRead(header, resolved, problems,
                new PluginStatus(plugin, false, 0, note is null ? PluginReadResult.Read : PluginReadResult.NoStrings, note, records.Count, named, header.IsLocalized));
        }

        // Read only when an objective's text is not in .STRINGS, by which time the plugin's names are kept:
        // a .DLSTRINGS that cannot be read is noted, and the plugin stays read, not Failed.
        private static Dictionary<uint, string> ReadDlStrings(string plugin, IDataFiles files, string language, List<string> problems)
        {
            var name = StringTable.FileName(plugin, language, "DLSTRINGS");
            try
            {
                return ReadStrings(files, name, lengthPrefixed: true) ?? [];
            }
            catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
            {
                problems.Add($"{plugin}: {name} could not be read, so some quest objectives have no text: {e.Message}");
                return [];
            }
        }

        private static string? Lookup(Dictionary<uint, string>? table, uint stringId) =>
            stringId != 0 && table is not null && table.TryGetValue(stringId, out var s) ? s : null;

        private static Dictionary<uint, string>? ReadStrings(IDataFiles files, string name, bool lengthPrefixed)
        {
            using var stream = files.Open(name);
            if (stream is null)
            {
                return null;
            }

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return StringTable.Read(buffer.ToArray(), lengthPrefixed);
        }
    }

    /// <summary>
    /// A record with its name looked up (null if it has none), why it has none (null if it has one, or for a
    /// map marker), and a quest's objective texts by index (QUST records only).
    /// </summary>
    internal readonly record struct ResolvedRecord(NamedRecord Record, string? Name, string? UnnamedReason, Dictionary<int, string>? Objectives);

    /// <summary>A plugin's form ID as the game numbers it in this load order; null if its owner is not loaded.</summary>
    public static uint? LoadOrderId(uint formId, PluginHeader header, string plugin, IReadOnlyDictionary<string, (bool Light, int Index)> slots)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(slots);
        var master = (int)(formId >> 24);
        var owner = master < header.Masters.Count ? header.Masters[master] : plugin;
        if (!slots.TryGetValue(owner, out var slot))
        {
            return null;
        }

        return slot.Light
            ? 0xFE000000u | ((uint)slot.Index << 12) | (formId & 0xFFF)
            : ((uint)slot.Index << 24) | (formId & 0xFFFFFF);
    }
}

/// <summary>What came of reading one plugin.</summary>
public enum PluginReadResult
{
    /// <summary>Read, names included.</summary>
    Read,

    /// <summary>Not in the Data folder (or its archives).</summary>
    Missing,

    /// <summary>Read, but a localised plugin whose strings file is missing or unreadable, so its names are not known.</summary>
    NoStrings,

    /// <summary>The file could not be read or is malformed.</summary>
    Failed,
}

/// <summary>One plugin of a load order and what came of reading it.</summary>
/// <param name="Name">The plugin's file name.</param>
/// <param name="Light">Loaded in the light (FE) slot.</param>
/// <param name="Index">Its place in the save's plugin list (or light plugin list).</param>
/// <param name="Result">What came of reading it.</param>
/// <param name="Note">Why it was not read or its names are missing; null when read in full.</param>
/// <param name="Records">Records with an editor ID or a name that were read.</param>
/// <param name="Named">Of those, the records given a name.</param>
/// <param name="Localized">Its names are in strings files.</param>
public sealed record PluginStatus(string Name, bool Light, int Index, PluginReadResult Result, string? Note, int Records, int Named, bool Localized);

/// <summary>A record a plugin holds without a name: its type, editor ID, the last plugin that defines it, and why it has no name.</summary>
public sealed record UnnamedRecord(string Type, string? EditorId, string Plugin, string Reason);

/// <summary>See <see cref="PluginFormNames.EditorIds"/>.</summary>
internal sealed class EditorIdNames(PluginFormNames plugins) : IFormNames
{
    public string? Name(uint formId) =>
        plugins.Unnamed(formId) is { EditorId: { Length: > 0 } id } ? id + PluginFormNames.EditorIdSuffix : null;
}

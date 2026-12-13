using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

public sealed record CrimeRow(string Hold, long CounterA, long CounterB);

/// <summary>A cleared location, with its map marker when the Map tab plots one (see <see cref="MapViewModel"/>).</summary>
public sealed record ClearedPlace(string Name, MapMarker? Marker)
{
    public bool OnMap => Marker is not null;

    public string ShowLabel => $"Show {Name} on the map";
}

/// <summary>
/// The World tab: cleared locations, map markers, words of power, word walls, crime records and the
/// save's plugins. Most of it is labelled inferred or heuristic in the explorer record, and the UI says so.
/// </summary>
public sealed class WorldViewModel
{
    /// <param name="record">The explorer record.</param>
    /// <param name="map">The Map tab, to link cleared locations to their markers; none if null.</param>
    public WorldViewModel(ExplorerRecord record, MapViewModel? map = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        long Stat(string name) => record.Stats.GetValueOrDefault(name);

        Map = map;
        Cleared = ChipGroup.From(record.LocationsCleared);
        ClearedPlaces = [.. Cleared.Named.Select(c => new ClearedPlace(c.Text, map?.ClearedMarker(c.Text)))];
        ClearedUnnamed = new ChipGroup([], Cleared.Unnamed);
        ClearedSummary = $"{Cleared.Named.Count + Cleared.Unnamed.Count} cleared. The game's Dungeons Cleared statistic is " +
            $"{Formats.Number(Stat("Dungeons Cleared"))}.";

        var markers = record.MapMarkersInferred;
        int Flag(long f) => markers.Count(m => m.Flag == f);
        HasMarkers = markers.Count > 0;
        Markers =
        [
            new("Discovered (fast travel)", Formats.Number(Flag(3))),
            new("Seen on the map only", Formats.Number(Flag(1))),
            new("Not shown", Formats.Number(Flag(0))),
            new("Locations Discovered (game statistic)", Formats.Number(Stat("Locations Discovered"))),
        ];

        WordsSummary = $"{Formats.Number(Stat("Words Of Power Learned"))} learned, {Formats.Number(Stat("Words Of Power Unlocked"))} unlocked, " +
            $"{Formats.Number(Stat("Dragon Souls Collected"))} dragon souls collected" +
            $", so {Formats.Number(record.DragonSoulsUnspentDerived)} unspent.";
        var words = record.WordsOfPower
            .Select(w => (w.Name, Unlocked: w.UnlockedInferred))
            .Select(w => new Chip(w.Name + (w.Unlocked ? " (unlocked)" : ""), ShownNames.HasNoName(w.Name), Inferred: w.Unlocked))
            .ToList();
        Words = new ChipGroup([.. words.Where(c => !c.Unnamed)], [.. words.Where(c => c.Unnamed)]);
        WordWalls = [.. record.WordWallsInferred.Select(w => new LabelValue(w.Location, w.Shout))];

        Crime = [.. record.CrimeInferred.Select(c => new CrimeRow(c.Hold, c.CounterA, c.CounterB))];

        Plugins = ChipGroup.From([.. record.Plugins, .. record.Light]);
    }

    public static string ClearedHelp =>
        "Locations whose change record carries the cleared flag (UESP's change-form flags). The map pin shows a " +
        "location's map marker on the Map tab, when one was found: through the location's record in the game's files, " +
        "or else by name (inferred); it needs the Data folder. " + Formats.UnnamedHelp;

    public static string MarkersHelp =>
        "Map markers the save has a record for, counted by the marker's flag. What each flag value means is inferred " +
        "from comparing saves, not documented. Most markers' names and positions are in the game's data files: " +
        "when the Data folder is known, names come from there and the Map tab places those markers.";

    public static string WordsHelp =>
        "Unspent souls are souls collected minus words unlocked, which assumes souls were spent only on words. " +
        "The words listed are the save's word-of-power records; \"unlocked\" is a heuristic reading of the record " +
        "(a non-zero third byte). " + Formats.UnnamedHelp;

    public static string WordWallsHelp =>
        "Cleared locations matched by name to UESP's list of word walls. Clearing a location does not prove the wall " +
        "was read, so this is inferred.";

    public static string CrimeHelp =>
        "Holds whose crime faction has crime data in the save. The save stores two counters; whether they are gold " +
        "or numbers of crimes is not confirmed, so compare them with the bounty shown in the game. Heuristic.";

    public static string PluginsHelp =>
        "The save's load order: full plugins, then light plugins. A form ID's first two digits are its plugin's place " +
        "among the full plugins; a light plugin's IDs start FE followed by its place among the light plugins.";

    public ChipGroup Cleared { get; }

    /// <summary>Named cleared locations, each with a link to its map marker where one was matched.</summary>
    public IReadOnlyList<ClearedPlace> ClearedPlaces { get; }

    /// <summary>Cleared locations with no name, folded away as elsewhere.</summary>
    public ChipGroup ClearedUnnamed { get; }

    public MapViewModel? Map { get; }

    public bool HasMap => Map is { HasPositions: true };

    public string ClearedSummary { get; }

    public bool HasMarkers { get; }

    public IReadOnlyList<LabelValue> Markers { get; }

    public string WordsSummary { get; }

    public ChipGroup Words { get; }

    public IReadOnlyList<LabelValue> WordWalls { get; }

    public bool HasWordWalls => WordWalls.Count > 0;

    public IReadOnlyList<CrimeRow> Crime { get; }

    public bool HasCrime => Crime.Count > 0;

    public ChipGroup Plugins { get; }

    public string PluginsTitle => $"Plugins ({Plugins.Named.Count})";
}

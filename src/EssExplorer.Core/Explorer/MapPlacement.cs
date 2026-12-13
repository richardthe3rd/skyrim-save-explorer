using System.Globalization;

namespace EssExplorer.Core.Explorer;

/// <summary>
/// A map marker with a world position: stored in the save, or else where the game's files place it
/// (<see cref="FromGameFiles"/>). Flag 3, 1, 0: discovered, seen only, not shown (inferred).
/// </summary>
public sealed record MapMarker(string Id, double X, double Y, long Flag, string? Name = null, bool FromGameFiles = false)
{
    /// <summary>The cleared location this marker stands for, if one was matched (see <see cref="MapPlacement.Place"/>).</summary>
    public string? Cleared { get; init; }

    /// <summary>The cleared location was matched by name, not through the location record: inferred.</summary>
    public bool ClearedByName { get; init; }
}

/// <summary>Where a save's map markers and the save itself go on the map of Skyrim's main world.</summary>
public static class MapPlacement
{
    /// <summary>Skyrim's main world space (Skyrim.esm), the only one the markers' positions are in.</summary>
    public const string Tamriel = "0000003C";

    /// <summary>Skyrim.esm is always first in the load order, so Tamriel keeps its form ID.</summary>
    private const uint TamrielId = 0x3C;

    /// <summary>
    /// The save's markers that have a position: the save's own, else (with <paramref name="placed"/>) where the
    /// game's files put the marker in Tamriel. Each cleared location is then matched to one of them: first through
    /// the location record's world location marker (MNAM, from the game's files), exact when that is a map marker,
    /// which UESP does not promise; otherwise by the marker's name being the location's, which is inferred and
    /// marked <see cref="MapMarker.ClearedByName"/>. A name shared by two markers matches neither.
    /// </summary>
    public static IReadOnlyList<MapMarker> Place(ExplorerRecord record, IMapMarkers? placed)
    {
        ArgumentNullException.ThrowIfNull(record);
        return MarkCleared(record, [.. record.MapMarkersInferred.Select(m => Locate(m, placed)).OfType<MapMarker>()], placed);
    }

    /// <summary>The save's position when it was made outdoors in <see cref="Tamriel"/>.</summary>
    public static (double X, double Y)? WorldPosition(ExplorerRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var p = record.Position;
        return p.Outdoors && p.Worldspace == Tamriel ? (p.X, p.Y) : null;
    }

    private static MapMarker? Locate(MapMarkerState m, IMapMarkers? placed)
    {
        if (m.Position is { Count: >= 2 } pos)
        {
            return new MapMarker(m.Id, pos[0], pos[1], m.Flag, m.Name);
        }

        return placed is not null && uint.TryParse(m.Id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var refId)
            && placed.MarkerPosition(refId) is { World: TamrielId } p
            ? new MapMarker(m.Id, p.X, p.Y, m.Flag, m.Name, FromGameFiles: true)
            : null;
    }

    private static List<MapMarker> MarkCleared(ExplorerRecord record, List<MapMarker> markers, IMapMarkers? placed)
    {
        var byId = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < markers.Count; i++)
        {
            byId.TryAdd(markers[i].Id, i);
        }

        var byName = markers.Select((m, i) => (m.Name, i)).Where(x => x.Name is not null && !ShownNames.HasNoName(x.Name))
            .GroupBy(x => x.Name!, StringComparer.Ordinal).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().i, StringComparer.Ordinal);
        var ids = record.LocationsClearedIds;
        for (var n = 0; n < record.LocationsCleared.Count; n++)
        {
            var name = record.LocationsCleared[n];
            var viaRecord = n < ids.Count && placed is not null
                && uint.TryParse(ids[n], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var location)
                && placed.LocationMarker(location) is { } refId
                && byId.TryGetValue(refId.ToString("X8", CultureInfo.InvariantCulture), out var i) ? i : (int?)null;
            if (viaRecord is { } r)
            {
                markers[r] = markers[r] with { Cleared = name, ClearedByName = false };
            }
            else if (byName.TryGetValue(name, out var j) && markers[j].Cleared is null)
            {
                markers[j] = markers[j] with { Cleared = name, ClearedByName = true };
            }
        }

        return markers;
    }
}

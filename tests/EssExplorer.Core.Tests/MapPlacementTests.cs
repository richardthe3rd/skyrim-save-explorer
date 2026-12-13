using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Map markers placed and cleared locations matched to them, on Save 7's record with made-up markers and
/// locations (names and positions are invented, not the game's).
/// </summary>
public class MapPlacementTests
{
    private static readonly Lazy<ExplorerRecord> Save7 = new(() =>
        new ExplorerData().Read(Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single(), ExplorerSections.None));

    private const uint Tamriel = 0x3C;

    private sealed class Placed(Dictionary<uint, (uint World, double X, double Y)> positions, Dictionary<uint, uint>? locations = null) : IMapMarkers
    {
        public (uint World, double X, double Y)? MarkerPosition(uint refId) => positions.TryGetValue(refId, out var p) ? p : null;

        public uint? LocationMarker(uint locationId) => locations is not null && locations.TryGetValue(locationId, out var r) ? r : null;
    }

    private static MapMarkerState Marker(string id, string name, long? x = null, long? y = null) =>
        new(id, name, 3, x is null ? null : [x.Value, y!.Value, 0]);

    private static ExplorerRecord With(MapMarkerState[] markers, (string Id, string Name)[]? cleared = null) => Save7.Value with
    {
        MapMarkersInferred = markers,
        LocationsCleared = [.. (cleared ?? []).Select(c => c.Name)],
        LocationsClearedIds = [.. (cleared ?? []).Select(c => c.Id)],
    };

    [Fact]
    public void Markers_take_the_saves_position_else_the_game_files_in_Tamriel_only()
    {
        var record = With(
        [
            Marker("00000A01", "Place A", 10, 20), // stored in the save
            Marker("00000A02", "Place B"), // placed in Tamriel by the game's files
            Marker("00000A03", "Place C"), // placed in another world
            Marker("00000A04", "Place D"), // unknown to the game's files
        ]);
        var placed = new Placed(new()
        {
            [0x00000A01] = (Tamriel, -1, -1), // the save's own position wins
            [0x00000A02] = (Tamriel, 300, 400),
            [0x00000A03] = (0x01000E28, 5, 5),
        });

        Assert.Equal([new MapMarker("00000A01", 10, 20, 3, "Place A")], MapPlacement.Place(record, null));
        Assert.Equal(
            [new MapMarker("00000A01", 10, 20, 3, "Place A"), new MapMarker("00000A02", 300, 400, 3, "Place B", FromGameFiles: true)],
            MapPlacement.Place(record, placed));
    }

    [Fact]
    public void A_cleared_location_is_matched_through_its_record_first_then_by_a_unique_name()
    {
        var record = With(
            [
                Marker("00000A01", "Place A", 1, 1),
                Marker("00000A02", "Place B", 2, 2),
                Marker("00000A03", "Twin", 3, 3),
                Marker("00000A04", "Twin", 4, 4), // a name two markers share matches neither
                Marker("00000A05", "00000B05", 5, 5), // an unnamed marker is not matched by name
                Marker("00000A06", "Elsewhere", 6, 6),
            ],
            [("00000B01", "Not Its Name"), ("00000B02", "Place B"), ("00000B03", "Twin"), ("00000B05", "00000B05")]);
        // The location record 00000B01 names marker 00000A06 as its world location marker (MNAM).
        var placed = new Placed([], new() { [0x00000B01] = 0x00000A06 });

        var markers = MapPlacement.Place(record, placed).ToDictionary(m => m.Id);

        Assert.Equal(("Not Its Name", false), (markers["00000A06"].Cleared, markers["00000A06"].ClearedByName));
        Assert.Equal(("Place B", true), (markers["00000A02"].Cleared, markers["00000A02"].ClearedByName)); // inferred
        Assert.Null(markers["00000A03"].Cleared);
        Assert.Null(markers["00000A04"].Cleared);
        Assert.Null(markers["00000A05"].Cleared);
        Assert.Null(markers["00000A01"].Cleared);
    }

    [Fact]
    public void A_cleared_location_without_a_record_ID_is_matched_by_name()
    {
        var record = With([Marker("00000A01", "Place A", 1, 1), Marker("00000A02", "Place B", 2, 2)], [("00000B01", "Place A")]);
        record = record with { LocationsCleared = ["Place A", "Place B"] }; // more names than record IDs
        var placed = new Placed([], new() { [0x00000B01] = 0x00000A01 });

        var markers = MapPlacement.Place(record, placed).ToDictionary(m => m.Id);

        Assert.Equal(("Place A", false), (markers["00000A01"].Cleared, markers["00000A01"].ClearedByName));
        Assert.Equal(("Place B", true), (markers["00000A02"].Cleared, markers["00000A02"].ClearedByName));
    }

    [Fact]
    public void Without_the_game_files_cleared_locations_match_by_name_only()
    {
        var record = With([Marker("00000A01", "Place A", 1, 1)], [("00000B01", "Place A")]);

        var marker = Assert.Single(MapPlacement.Place(record, null));

        Assert.Equal(("Place A", true), (marker.Cleared, marker.ClearedByName));
    }

    [Theory]
    [InlineData("0000003C", true, true)]
    [InlineData("0000003C", false, false)] // indoors
    [InlineData("01000E28", true, false)] // another world
    public void A_save_has_a_map_position_only_outdoors_in_Tamriel(string world, bool outdoors, bool onMap)
    {
        var record = Save7.Value with { Position = Save7.Value.Position with { Worldspace = world, Outdoors = outdoors, X = 7, Y = 8 } };

        Assert.Equal(onMap ? (7d, 8d) : null, MapPlacement.WorldPosition(record));
    }
}

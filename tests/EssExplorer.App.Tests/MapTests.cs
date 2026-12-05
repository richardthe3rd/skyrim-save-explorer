using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Tests;

/// <summary>The Map tab: markers, this save's position, the save trail and the optional picture.</summary>
public class MapTests
{
    [AvaloniaFact]
    public async Task Markers_with_positions_and_this_save_are_plotted()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var map = vm.Details!.Map!;
        var record = new Core.Explorer.ExplorerData().Read(Ui.Save7);
        var withPosition = record.MapMarkersInferred.Count(m => m.Position is not null);

        Ui.SelectTab(window, "Map");

        Assert.Equal(withPosition, map.Markers.Count);
        Assert.NotNull(map.Here); // Save 7 was made outdoors in Tamriel
        Assert.True(Ui.Find<Views.MapView>(window, "MapCanvas").IsEffectivelyVisible);
        Assert.Contains("The cross marks where this save was made.", map.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Markers_without_a_stored_position_are_placed_from_the_game_files()
    {
        var record = new Core.Explorer.ExplorerData().Read(Ui.Save7);
        var markers = record.MapMarkersInferred;
        var stored = markers.First(m => m.Position is not null);
        var missing = markers.Where(m => m.Position is null).Select(m => uint.Parse(m.Id, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var placed = new FakeMarkers(new()
        {
            [missing[0]] = (0x3C, 1000, 2000),
            [missing[1]] = (0x01000E28, 5, 5), // another world (Solstheim-like): not on this map
            [uint.Parse(stored.Id, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)] = (0x3C, -1, -1),
        });
        var timeline = new TimelineViewModel([], (_, _) => throw new InvalidOperationException());
        var image = new MapImageViewModel(new MapImageSettings(), () => { });

        var plain = new MapViewModel(record, timeline, image);
        var map = new MapViewModel(record, timeline, image, placed);

        Assert.Equal(plain.Markers.Count + 1, map.Markers.Count);
        var added = Assert.Single(map.Markers, m => m.FromGameFiles);
        Assert.Equal((1000d, 2000d), (added.X, added.Y));
        Assert.EndsWith("(position from the game's files)", added.Describe(), StringComparison.Ordinal);
        Assert.DoesNotContain(map.Markers, m => m.X == -1); // the save's own position wins
        Assert.Contains("1 more are placed from the game's files.", map.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Restoring_the_saved_picture_settings_writes_nothing()
    {
        var saves = 0;
        var image = new MapImageViewModel(new MapImageSettings { Scale = 140, ShiftX = 5, ShiftY = -5, Opacity = 60 }, () => saves++);

        image.FlushPendingSave();

        Assert.Equal(0, saves); // and no timer was made: this test runs off Avalonia's UI thread
        Assert.Equal(140, image.Scale);
    }

    [Fact]
    public void The_picture_is_placed_in_world_units_whatever_the_save_plots()
    {
        const double cell = 4096;
        var image = new MapImageViewModel(new MapImageSettings { Scale = 100, ShiftX = 0, ShiftY = 0 }, () => { });

        // A 2:1 picture at 100 % spans the 120-cell reference width, centred on the world origin.
        Assert.Equal((-60 * cell, 30 * cell, 120 * cell, 60 * cell), image.WorldArea(2000, 1000));

        // Shifts are percentages of the fixed reference area, not of whatever area a save's marks fill.
        image.ShiftX = 10; // 12 cells east
        image.ShiftY = 10; // 10 cells south
        image.Scale = 50;
        Assert.Equal((-18 * cell, 5 * cell, 60 * cell, 30 * cell), image.WorldArea(2000, 1000));
    }

    [Fact]
    public void A_save_with_no_position_still_shows_the_trail()
    {
        var saved = new Core.Explorer.ExplorerData().Read(Ui.Save7);
        var record = saved with { MapMarkersInferred = [], Position = saved.Position with { Outdoors = false } }; // indoors, no markers
        var timeline = new TimelineViewModel([], (_, _) => throw new InvalidOperationException());
        var map = new MapViewModel(record, timeline, new MapImageViewModel(new MapImageSettings(), () => { }));
        Assert.False(map.HasPositions);

        var raised = new List<string?>();
        map.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        timeline.Points.Add(new TimelinePoint("Save 1", 1, "", 1, "", "", new Dictionary<string, double>()) { WorldPosition = (10, 20) });
        _ = map.LoadTrailAsync();

        Assert.True(map.HasPositions);
        Assert.Contains(nameof(MapViewModel.HasPositions), raised);
    }

    private sealed class FakeMarkers(Dictionary<uint, (uint World, double X, double Y)> positions) : Core.Explorer.IMapMarkers
    {
        public (uint World, double X, double Y)? MarkerPosition(uint refId) => positions.TryGetValue(refId, out var p) ? p : null;
    }

    [AvaloniaFact]
    public async Task The_trail_has_one_square_per_outdoor_save_of_the_character()
    {
        using var dir = new TempDir();
        var name = Path.GetFileName(Ui.Save7);
        var older = dir.File(name.Replace("Save7_", "Quicksave0_", StringComparison.Ordinal));
        File.Copy(Ui.Save7, dir.File(name));
        File.Copy(Ui.Save7, older);
        Ui.MoveHeaderTime(older, TimeSpan.FromMinutes(-1));
        var (window, vm) = await Ui.OpenAsync(dir.Path);

        Ui.SelectTab(window, "Map");
        await vm.Details!.Map!.LoadTrailAsync();

        Assert.Equal(["Quicksave", "Save 7"], vm.Details.Map.Trail.Select(t => t.Save));
    }

    [AvaloniaFact]
    public async Task A_picture_is_shown_remembered_and_removed()
    {
        using var dir = new TempDir();
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves);
        var png = dir.File("map.png");
        using (var frame = window.CaptureRenderedFrame())
        {
            frame!.Save(png, new PngBitmapEncoderOptions());
        }

        var settings = new AppSettings { FilePath = dir.File("settings.json") };
        var image = new MapImageViewModel(settings.Map, settings.Save);

        image.Load(dir.File("missing.png"));
        Assert.False(image.HasImage);
        Assert.Contains("could not be shown", image.Status, StringComparison.Ordinal);
        Assert.Null(settings.Map.Path);

        image.Load(png);
        image.Scale = 120;
        image.Scale = 140; // a drag: the file is written once the slider rests
        Assert.True(image.HasImage);
        Assert.NotEqual(140, AppSettings.Load(settings.FilePath).Map.Scale);
        image.FlushPendingSave();
        var reloaded = AppSettings.Load(settings.FilePath);
        Assert.Equal(png, reloaded.Map.Path);
        Assert.Equal(140, reloaded.Map.Scale);
        Assert.True(new MapImageViewModel(reloaded.Map, () => { }).HasImage);

        image.Remove();
        Assert.Null(AppSettings.Load(settings.FilePath).Map.Path);
    }
}

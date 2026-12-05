using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using EssExplorer.App.Services;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

/// <summary>
/// A map marker with a world position: stored in the save, or else where the game's files place it
/// (<see cref="FromGameFiles"/>). Flag 3, 1, 0: discovered, seen only, not shown (inferred).
/// </summary>
public sealed record MapMarker(string Id, double X, double Y, long Flag, string? Name = null, bool FromGameFiles = false)
{
    public string Describe() =>
        $"{(Name is null || Name == Id ? $"Marker {Id}" : Name)}: {Flag switch { 3 => "discovered", 1 => "seen on the map only", _ => "not shown" }}" +
        (FromGameFiles ? " (position from the game's files)" : "");
}

/// <summary>Where one of the character's saves was made.</summary>
public sealed record TrailPoint(double X, double Y, string Save, double Hours, long Level)
{
    public string Describe() => $"{Save}, {Hours.ToString("0.0", CultureInfo.CurrentCulture)} h played, level {Level}";
}

/// <summary>
/// The picture under the map: shared by every save and remembered in the settings. No picture ships
/// with the app; the user picks one (for example a screenshot of the in-game map) and aligns it.
/// </summary>
public sealed partial class MapImageViewModel : ObservableObject
{
    /// <summary>How long the sliders must rest before their values are written to the settings file.</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    private readonly MapImageSettings settings;
    private readonly Action save;
    private DispatcherTimer? pendingSave;
    private bool restored; // false while the constructor copies the saved values in: nothing to write then

    public MapImageViewModel(MapImageSettings settings, Action save)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
        this.save = save;
        Scale = settings.Scale;
        ShiftX = settings.ShiftX;
        ShiftY = settings.ShiftY;
        Opacity = settings.Opacity;
        restored = true;
        if (settings.Path is { } path)
        {
            Load(path, remember: false);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    public partial Bitmap? Image { get; private set; }

    public bool HasImage => Image is not null;

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial double Scale { get; set; }

    [ObservableProperty]
    public partial double ShiftX { get; set; }

    [ObservableProperty]
    public partial double ShiftY { get; set; }

    [ObservableProperty]
    public partial double Opacity { get; set; }

    /// <summary>
    /// The fixed world area the sliders are measured against, in world units (4096 per cell), centred
    /// on the world origin. Fixed so that a picture, once aligned, stays on the same places whatever a
    /// save plots. Heuristic: roughly the size of Skyrim's exterior (120 by 100 cells), not a measured bound.
    /// </summary>
    public const double ReferenceWidth = 120 * 4096, ReferenceHeight = 100 * 4096;

    /// <summary>
    /// Where the picture lies in the world: its west and north edges and its size, in world units (north
    /// is +Y). Its width is <see cref="Scale"/> % of <see cref="ReferenceWidth"/>, its height follows the
    /// picture's shape, and its centre is moved right by <see cref="ShiftX"/> % of the reference width and
    /// down (south) by <see cref="ShiftY"/> % of the reference height.
    /// </summary>
    public (double West, double North, double Width, double Height) WorldArea(double pixelWidth, double pixelHeight)
    {
        var width = ReferenceWidth * Scale / 100;
        var height = pixelWidth > 0 ? width * pixelHeight / pixelWidth : 0;
        var centreX = ShiftX * ReferenceWidth / 100;
        var centreY = -ShiftY * ReferenceHeight / 100;
        return (centreX - (width / 2), centreY + (height / 2), width, height);
    }

    /// <summary>Show the picture at <paramref name="path"/> under the map and remember it.</summary>
    public void Load(string path, bool remember = true)
    {
        try
        {
            Image = new Bitmap(path);
            Status = System.IO.Path.GetFileName(path);
            if (remember)
            {
                settings.Path = path;
                save();
            }
        }
#pragma warning disable CA1031 // a missing or unsupported picture is reported beside the map, not fatal
        catch (Exception e)
#pragma warning restore CA1031
        {
            Image = null;
            Status = $"{System.IO.Path.GetFileName(path)} could not be shown: {e.Message}";
        }
    }

    public void Remove()
    {
        Image = null;
        Status = "";
        settings.Path = null;
        save();
    }

    partial void OnScaleChanged(double value) => Store(() => settings.Scale = value);

    partial void OnShiftXChanged(double value) => Store(() => settings.ShiftX = value);

    partial void OnShiftYChanged(double value) => Store(() => settings.ShiftY = value);

    partial void OnOpacityChanged(double value) => Store(() => settings.Opacity = value);

    // A slider raises a change for every step of a drag: the value is kept at once, and the file is
    // written once the slider has rested for SaveDelay (on the UI thread's timer, so no second thread).
    private void Store(Action set)
    {
        set();
        if (!restored)
        {
            // Copying the saved values in needs no write, and must not create the timer: that would
            // tie Avalonia's UI dispatcher to whatever thread built this view model (in tests, a
            // worker thread, which then breaks the headless UI tests that start after it).
            return;
        }

        if (pendingSave is null)
        {
            pendingSave = new DispatcherTimer { Interval = SaveDelay };
            pendingSave.Tick += (_, _) => FlushPendingSave();
        }

        pendingSave.Stop();
        pendingSave.Start();
    }

    /// <summary>Write a slider change still waiting for <see cref="SaveDelay"/> now (for example as the app closes).</summary>
    public void FlushPendingSave()
    {
        if (pendingSave is { IsEnabled: true })
        {
            pendingSave.Stop();
            save();
        }
    }
}

/// <summary>
/// The Map tab: map markers that carry a world position, where this save was made, and the trail of
/// the character's saves (from the Timeline, read when the tab is shown). North is up.
/// </summary>
public sealed partial class MapViewModel : ObservableObject
{
    /// <summary>Skyrim's main world space (Skyrim.esm), the only one the markers' positions are in.</summary>
    public const string Tamriel = "0000003C";

    /// <param name="record">The explorer record.</param>
    /// <param name="timeline">The character's Timeline, for the trail of saves.</param>
    /// <param name="image">The shared map picture.</param>
    /// <param name="placed">Where the game's files place markers, for those the save stores no position for; null without a Data folder.</param>
    public MapViewModel(ExplorerRecord record, TimelineViewModel timeline, MapImageViewModel image, IMapMarkers? placed = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(timeline);
        Timeline = timeline;
        Image = image;
        var all = record.MapMarkersInferred;
        Markers = [.. all.Select(m => Locate(m, placed)).OfType<MapMarker>()];
        Here = WorldPosition(record);
        var discovered = all.Count(m => m.Flag == 3);
        var fromSave = Markers.Where(m => !m.FromGameFiles).ToList();
        var fromFiles = Markers.Count - fromSave.Count;
        Summary = $"{fromSave.Count(m => m.Flag == 3)} of {discovered} discovered markers carry a position in the save, " +
            $"{fromSave.Count(m => m.Flag == 1)} seen only, {fromSave.Count(m => m.Flag == 0)} not shown. " +
            (fromFiles > 0 ? $"{fromFiles} more are placed from the game's files. " : "") +
            (Here is null ? "This save was made indoors or outside Skyrim's main world, so it has no map position." : "The cross marks where this save was made.");
        Trail = BuildTrail();
    }

    /// <summary>Skyrim.esm is always first in the load order, so Tamriel keeps its form ID.</summary>
    private const uint TamrielId = 0x3C;

    private static MapMarker? Locate(MapMarkerState m, IMapMarkers? placed)
    {
        var (id, flag, name) = (m.Id, m.Flag, m.Name);
        if (m.Position is { Count: >= 2 } pos)
        {
            return new MapMarker(id, pos[0], pos[1], flag, name);
        }

        return placed is not null && uint.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var refId)
            && placed.MarkerPosition(refId) is { World: TamrielId } p
            ? new MapMarker(id, p.X, p.Y, flag, name, FromGameFiles: true)
            : null;
    }

    public static string Help =>
        "World positions from the save, north up, gridlines every 10 cells. Only some markers store a position; " +
        "when the game's Data folder is known, the others are placed where the game's files put them. What each " +
        "marker flag means is inferred. Squares joined by a dashed line are where each of the " +
        "character's saves was made outdoors, in order of play time (read with the Timeline). Cleared dungeons " +
        "are not plotted: the save stores no position for them. Hover a mark for details.";

    public static string ImageHelp =>
        "No map picture ships with the app. Choose one you have, such as a screenshot of the in-game map, then use " +
        "the sliders until the marker dots sit on the matching icons. The alignment is kept in world positions, so " +
        "it holds for every save. The picture and its alignment are remembered.";

    public TimelineViewModel Timeline { get; }

    public MapImageViewModel Image { get; }

    public IReadOnlyList<MapMarker> Markers { get; }

    public (double X, double Y)? Here { get; }

    public string Summary { get; }

    /// <summary>Something to draw: a marker, this save's position, or another save's (the trail).</summary>
    public bool HasPositions => Markers.Count > 0 || Here is not null || Trail.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPositions))]
    public partial IReadOnlyList<TrailPoint> Trail { get; private set; }

    [ObservableProperty]
    public partial bool ShowDiscovered { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowSeen { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHidden { get; set; }

    [ObservableProperty]
    public partial bool ShowTrail { get; set; } = true;

    /// <summary>The save's position when it was made outdoors in <see cref="Tamriel"/>.</summary>
    public static (double X, double Y)? WorldPosition(ExplorerRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var p = record.Position;
        return p.Outdoors && p.Worldspace == Tamriel ? (p.X, p.Y) : null;
    }

    /// <summary>Read the character's saves (once, shared with the Timeline) and draw their trail.</summary>
    public async Task LoadTrailAsync()
    {
        await Timeline.EnsureLoadedAsync();
        Trail = BuildTrail();
    }

    private List<TrailPoint> BuildTrail() =>
        [.. Timeline.Points.Where(p => p.WorldPosition is not null)
            .Select(p => new TrailPoint(p.WorldPosition!.Value.X, p.WorldPosition.Value.Y, p.Title, p.Hours, p.Level))];
}

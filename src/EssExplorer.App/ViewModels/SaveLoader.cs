using EssExplorer.App.Services;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;
using EssExplorer.Core.GameData;
using EssExplorer.Core.Library;

namespace EssExplorer.App.ViewModels;

/// <summary>A save read for showing: its explorer record and what its load order's plugins supply.</summary>
public sealed record LoadedSave(
    ExplorerRecord Record,
    IReadOnlyList<string> Plugins,
    IReadOnlyList<string> LightPlugins,
    IFormNames Names,
    IQuestObjectives? Objectives,
    IMapMarkers? Markers,
    PluginFormNames? Game);

/// <summary>
/// Reads saves for the main screen: explorer records, the names for each load order, and Timeline
/// values. It owns every cache that depends on the Data folder, so <see cref="ForgetNames"/> is the one
/// place a folder change has to reach. Saves are read through an <see cref="ISaveSource"/>. Reading runs on
/// <c>Task.Run</c>; the caches are thread-safe.
/// </summary>
public sealed class SaveLoader
{
    /// <summary>Timeline points kept: one per save, for a long playthrough's saves.</summary>
    private const int PointsKept = 10_000;

    private readonly GameNames names;
    private readonly Func<ISaveSource> saves;
    private readonly RecordCache<ExplorerRecord> records;
    private readonly RecordCache<TimelinePoint> points;
    private readonly Dictionary<string, TimelineViewModel> timelines = new(StringComparer.Ordinal);

    /// <param name="dataFolder">The game's Data folder now, or null; asked each time names are read.</param>
    /// <param name="saves">Where saves are read from now; asked each time one is read.</param>
    public SaveLoader(Func<string?> dataFolder, Func<ISaveSource> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        names = new GameNames(dataFolder);
        this.saves = saves;
        records = new(8, key => saves().Stamp(key));
        points = new(PointsKept, key => saves().Stamp(key));
    }

    /// <summary>The language of the strings files read.</summary>
    public string Language => names.Language;

    /// <summary>Read a save and its load order's names, objectives and map markers, on a worker.</summary>
    public async Task<LoadedSave> LoadAsync(string path)
    {
        var record = await Task.Run(() => Read(path));
        var (plugins, light) = (record.Plugins, record.Light);
        // Read on a worker as for the record; already cached when the record was built here.
        return await Task.Run(() => new LoadedSave(
            record, plugins, light, names.For(plugins, light), names.Objectives(plugins, light), names.Markers(plugins, light), names.Game(plugins, light)));
    }

    /// <summary>Read a save's explorer record on a worker (for example the previous save, for Changes).</summary>
    public Task<ExplorerRecord> ReadAsync(string path) => Task.Run(() => Read(path));

    /// <summary>One Timeline per character, kept until <see cref="ForgetSaves"/> so its saves are read once.</summary>
    public TimelineViewModel TimelineFor(CharacterViewModel? character)
    {
        if (character is null)
        {
            return new TimelineViewModel([], ReadPoint);
        }

        if (!timelines.TryGetValue(character.Key, out var timeline))
        {
            timeline = new TimelineViewModel([.. character.Saves.Reverse().Select(s => (s.Title, s.Path))], ReadPoint);
            timelines[character.Key] = timeline;
        }

        return timeline;
    }

    /// <summary>The saves folder may have changed: make each character's Timeline again when next asked.</summary>
    public void ForgetSaves()
    {
        foreach (var timeline in timelines.Values)
        {
            timeline.Pause(); // dropped: its reads are no longer wanted
        }

        timelines.Clear();
    }

    /// <summary>Stop reading every Timeline except <paramref name="shown"/>; each picks up where it stopped when shown again.</summary>
    public void PauseTimelinesExcept(TimelineViewModel? shown)
    {
        foreach (var timeline in timelines.Values.Where(t => !ReferenceEquals(t, shown)))
        {
            timeline.Pause();
        }
    }

    /// <summary>
    /// The Data folder changed: forget names and every record named with them, so saves read from now
    /// on are named from the current folder. Timeline values are kept: they use no plugin names.
    /// </summary>
    public void ForgetNames()
    {
        names.Clear();
        records.Clear();
    }

    private ExplorerRecord Read(string path) => records.GetOrAdd(path, Build);

    /// <summary>The explorer record, named from the game's plugins when the Data folder is known.</summary>
    private ExplorerRecord Build(string path)
    {
        var save = ReadSave(path);
        return new ExplorerData(names.For(save.Plugins, save.LightPlugins), names.IngredientEffects(save.Plugins, save.LightPlugins)).Read(save);
    }

    /// <summary>
    /// A save's Timeline values, kept while the save is unchanged. Read without
    /// quests, map markers or followers and without names: the Timeline uses none of them, and
    /// leaving them out makes a read three to four times faster (Save 7: about 50 ms, not 170).
    /// </summary>
    private TimelinePoint ReadPoint(string path, string title) =>
        points.GetOrAdd(path, p => TimelinePoint.From(new ExplorerData().Read(ReadSave(p), ExplorerSections.None), "")) with { Title = title };

    private SaveFile ReadSave(string path)
    {
        using var stream = saves().Open(path);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return SaveFileReader.DecodeFile(bytes.ToArray());
    }
}

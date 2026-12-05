using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

/// <summary>One save's values for the Timeline, taken from its explorer record.</summary>
public sealed record TimelinePoint(
    string Title,
    double Hours,
    string SavedAt,
    long Level,
    string Location,
    string GameDate,
    IReadOnlyDictionary<string, double> Values)
{
    public string HoursText => Hours.ToString("0.0", CultureInfo.CurrentCulture);

    /// <summary>Where the save was made, when outdoors in Skyrim's main world space; null otherwise.</summary>
    public (double X, double Y)? WorldPosition { get; init; }

    /// <summary>
    /// The statistics' names. The save leaves out a statistic whose value is 0, so a statistic another
    /// save has and this one lacks reads as 0 here; a missing skill or attribute stays missing.
    /// </summary>
    public IReadOnlySet<string> Statistics { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>True when a save that could not be read lies between this one and the one before it: the line breaks here.</summary>
    public bool AfterGap { get; init; }

    /// <summary>The values the Timeline can draw, in the order the picker lists them.</summary>
    public static TimelinePoint From(ExplorerRecord record, string title)
    {
        ArgumentNullException.ThrowIfNull(record);
        var h = record.Header;
        var values = new Dictionary<string, double>(StringComparer.Ordinal) { ["Level"] = h.Level };
        values["Gold carried"] = record.Inventory.Where(x => x.Id == "0000000F").Sum(x => x.Count);
        if (record.Player is { } player)
        {
            foreach (var (name, v) in player.AttributesMaximum)
            {
                values[$"{name} maximum"] = v;
            }
        }

        values["Ingredient effects known"] = record.IngredientsKnown.Sum(i => i.Effects.Count(e => e.Known));
        values["Books read (records)"] = record.BooksRead.Count;
        if (record.Player is { } p)
        {
            foreach (var (name, v) in p.SkillsBase)
            {
                values[name] = v;
            }
        }

        var statistics = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, v) in record.Stats)
        {
            if (values.TryAdd(name, v))
            {
                statistics.Add(name);
            }
        }

        return new TimelinePoint(
            title,
            PlayedHours(h.Playtime),
            Formats.SavedAt(h.SavedUtc),
            h.Level,
            h.Location,
            record.GameTime is { } game ? $"{game.Day} {game.Month}" : "",
            values)
        {
            WorldPosition = MapViewModel.WorldPosition(record),
            Statistics = statistics,
        };
    }

    /// <summary>The header's play time "hhh.mm.ss" in hours.</summary>
    public static double PlayedHours(string playtime)
    {
        ArgumentNullException.ThrowIfNull(playtime);
        var p = playtime.Split('.');
        return p.Length == 3
            && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var s)
            ? h + (m / 60.0) + (s / 3600.0)
            : 0;
    }
}

/// <summary>A value the picker offers; ticking it adds its chart.</summary>
public sealed partial class SeriesOption(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>One dot on a chart. <see cref="AfterGap"/>: no line joins it to the dot before.</summary>
public sealed record ChartPoint(double Hours, double Value, string Save, bool AfterGap = false)
{
    public string Text => $"{Save}, {Hours.ToString("0.0", CultureInfo.CurrentCulture)} h: {Formats.Number(Value)}";
}

/// <summary>One small chart: a value against hours played, one dot per save.</summary>
public sealed record SeriesChart(string Name, IReadOnlyList<ChartPoint> Points, double MaxHours)
{
    public double MaxValue => Points.Count == 0 ? 0 : Points.Max(p => p.Value);

    public string Latest => Points.Count == 0 ? "" : Formats.Number(Points[^1].Value);

    /// <summary>What a screen reader says for the chart; the table gives every value.</summary>
    public string Description => Points.Count == 0
        ? $"{Name}: no values"
        : $"{Name}: {Formats.Number(Points[0].Value)} at {Points[0].Hours:0.0} hours to {Formats.Number(Points[^1].Value)} at {Points[^1].Hours:0.0} hours";
}

/// <summary>
/// The Timeline tab: values across all of a character's saves, by hours played. Every save is read
/// when the tab is first shown (in the background, oldest first, one at a time), so a long playthrough
/// takes a moment; showing another character pauses the read (<see cref="Pause"/>).
/// </summary>
public sealed partial class TimelineViewModel : ObservableObject
{
    private static readonly string[] Defaults = ["Level", "Gold carried", "Magicka maximum", "Health maximum"];

    private readonly IReadOnlyList<(string Title, string Path)> saves;
    private readonly Func<string, string, TimelinePoint> read;
    private readonly List<SeriesOption> allOptions = [];
    private readonly HashSet<string> statistics = new(StringComparer.Ordinal);
    private Task? loading;
    private int run; // bumped by Pause: a read whose number is no longer current stops

    /// <param name="saves">The character's saves, oldest first.</param>
    /// <param name="read">Reads one save (path, title) into a point; runs on a worker thread.</param>
    public TimelineViewModel(IReadOnlyList<(string Title, string Path)> saves, Func<string, string, TimelinePoint> read)
    {
        ArgumentNullException.ThrowIfNull(saves);
        this.saves = saves;
        this.read = read;
        Status = saves.Count < 2
            ? "The Timeline needs at least two saves of this character."
            : $"{saves.Count} saves to read.";
    }

    public static string Help =>
        "One chart per value, against hours played, one dot per save. Each chart has its own scale from 0 to its " +
        "maximum. Skills are base levels. Hover a dot for its value; the table below lists the saves read.";

    public ObservableCollection<TimelinePoint> Points { get; } = [];

    public ObservableCollection<SeriesOption> Options { get; } = [];

    public ObservableCollection<SeriesChart> Charts { get; } = [];

    public IReadOnlyList<string> Failed => failed;

    /// <summary>The saves in <see cref="Failed"/> by path, for the diagnostics report (which shows no file names).</summary>
    public IReadOnlyList<(string Path, string Message)> FailedSaves => failedSaves;

    private readonly List<string> failed = [];
    private readonly List<(string Path, string Message)> failedSaves = [];

    [ObservableProperty]
    public partial string Status { get; set; }

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => FilterOptions();

    /// <summary>
    /// Read every save once; later calls return the same task. After <see cref="Pause"/>, starts again:
    /// the saves already read come back from the reader's cache at once.
    /// </summary>
    public Task EnsureLoadedAsync()
    {
        if (loading is null)
        {
            loading = saves.Count < 2 ? Task.CompletedTask : LoadAsync(++run);
        }

        return loading;
    }

    /// <summary>
    /// Stop reading after the save being read (another character is shown, or the folder changed). The
    /// Timeline is left as it was before reading began, and the next <see cref="EnsureLoadedAsync"/> starts again.
    /// </summary>
    public void Pause()
    {
        if (loading is { IsCompleted: false })
        {
            run++;
            loading = null; // a read started from now on runs beside the paused one, which stops after its current save
            Status = "Paused; reading goes on when the Timeline is shown again.";
        }
    }

    private async Task LoadAsync(int current)
    {
        var loaded = new List<(int Index, TimelinePoint Point)>();
        var unread = new List<int>(); // positions in save order of the saves that could not be read
        var fails = new List<(string Title, string Path, string Message)>();
        for (var i = 0; i < saves.Count; i++)
        {
            if (current != run)
            {
                return; // paused: leave every field to the next read
            }

            var (title, path) = saves[i];
            Status = $"Reading saves: {i + 1} of {saves.Count}…";
            try
            {
                loaded.Add((i, await Task.Run(() => read(path, title))));
            }
#pragma warning disable CA1031 // one unreadable save leaves a gap in the timeline, not an error page
            catch (Exception e)
#pragma warning restore CA1031
            {
                fails.Add((title, path, e.Message));
                unread.Add(i);
            }
        }

        if (current != run)
        {
            return; // paused while the last save was read
        }

        failed.AddRange(fails.Select(f => $"{f.Title}: {f.Message}"));
        failedSaves.AddRange(fails.Select(f => (f.Path, f.Message)));

        var points = WithGaps(loaded, unread);

        statistics.UnionWith(points.SelectMany(p => p.Statistics));

        Formats.Replace(Points, points);
        var first = points.FirstOrDefault()?.Values.Keys ?? [];
        foreach (var name in first.Concat(points.SelectMany(p => p.Values.Keys)).Distinct(StringComparer.Ordinal))
        {
            var option = new SeriesOption(name) { IsSelected = Defaults.Contains(name) };
            option.PropertyChanged += (_, _) => RefreshCharts();
            allOptions.Add(option);
        }

        FilterOptions();
        RefreshCharts();
        Status = $"{points.Count} saves, {(points.Count == 0 ? "" : $"{Points[0].HoursText} to {Points[^1].HoursText} hours played")}" +
            (failed.Count > 0 ? $"; {failed.Count} could not be read ({string.Join("; ", failed)})" : "") + ".";
        IsReady = points.Count > 0;
    }

    /// <summary>
    /// The points in play-time order (stable: equal play times keep the saves' order), each marked
    /// <see cref="TimelinePoint.AfterGap"/> when a save that could not be read was made between it and
    /// the point before it. An unreadable save's play time is unknown, so "between" is judged by save
    /// order (inferred: after a reload, play time and save order can disagree).
    /// </summary>
    internal static List<TimelinePoint> WithGaps(IReadOnlyList<(int Index, TimelinePoint Point)> read, IReadOnlyList<int> unread)
    {
        var ordered = read.OrderBy(r => r.Point.Hours).ToList();
        var result = new List<TimelinePoint>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var (index, point) = ordered[i];
            var gap = false;
            if (i > 0)
            {
                var (lo, hi) = (Math.Min(index, ordered[i - 1].Index), Math.Max(index, ordered[i - 1].Index));
                gap = unread.Any(u => u > lo && u < hi);
            }

            result.Add(point with { AfterGap = gap });
        }

        return result;
    }

    private void FilterOptions()
    {
        var q = Search.Trim();
        Formats.Replace(Options, allOptions.Where(o => q.Length == 0 || o.IsSelected || o.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));
    }

    private void RefreshCharts()
    {
        var maxHours = Points.Count == 0 ? 1 : Math.Max(1, Math.Ceiling(Points[^1].Hours));
        Formats.Replace(Charts, allOptions.Where(o => o.IsSelected).Select(o => new SeriesChart(o.Name, Series(o.Name), maxHours)));
    }

    /// <summary>
    /// One value across the saves read. A statistic a save leaves out is 0; a save without any other
    /// value, or an unreadable save, breaks the line.
    /// </summary>
    private List<ChartPoint> Series(string name)
    {
        var series = new List<ChartPoint>();
        var gap = false;
        foreach (var p in Points)
        {
            double? value = p.Values.TryGetValue(name, out var v) ? v : statistics.Contains(name) ? 0 : null;
            if (value is null)
            {
                gap = true;
                continue;
            }

            series.Add(new ChartPoint(p.Hours, value.Value, p.Title, series.Count > 0 && (gap || p.AfterGap)));
            gap = false;
        }

        return series;
    }
}

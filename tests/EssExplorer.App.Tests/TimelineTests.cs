using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Tests;

/// <summary>The Timeline tab: values across all of a character's saves.</summary>
public class TimelineTests
{
    [Fact]
    public async Task Saves_are_ordered_by_play_time_and_the_default_charts_are_drawn()
    {
        var timeline = new TimelineViewModel([("Save 3", "c"), ("Save 1", "a"), ("Save 2", "b")], Fake);

        await timeline.EnsureLoadedAsync();

        Assert.Equal(["Save 1", "Save 2", "Save 3"], timeline.Points.Select(p => p.Title));
        Assert.Equal(["Level", "Gold carried"], timeline.Charts.Select(c => c.Name));
        Assert.Equal([1.0, 2, 3], timeline.Charts[0].Points.Select(p => p.Value));
        Assert.True(timeline.IsReady);

        timeline.Options.Single(o => o.Name == "Destruction").IsSelected = true;
        Assert.Equal("Destruction", timeline.Charts[^1].Name);
        Assert.Equal("Destruction: 20 at 1.0 hours to 40 at 3.0 hours", timeline.Charts[^1].Description);

        timeline.Search = "dest";
        Assert.Equal(["Level", "Gold carried", "Destruction"], timeline.Options.Select(o => o.Name)); // ticked ones stay
    }

    [Fact]
    public async Task A_paused_read_stops_and_starts_again_when_shown()
    {
        var reads = 0;
        using var firstReadStarted = new ManualResetEventSlim();
        using var finishFirstRead = new ManualResetEventSlim();
        TimelinePoint Read(string path, string title)
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                firstReadStarted.Set();
                finishFirstRead.Wait(TimeSpan.FromSeconds(10)); // held until the test has paused, as the UI would
            }

            return Fake(path, title);
        }

        var timeline = new TimelineViewModel([("Save 1", "a"), ("Save 2", "b"), ("Save 3", "c")], Read);

        var loading = timeline.EnsureLoadedAsync();
        Assert.True(firstReadStarted.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        timeline.Pause(); // another character is shown while the first save is read
        finishFirstRead.Set();
        await loading;
        Assert.Equal(1, reads); // stopped after the save being read
        Assert.Empty(timeline.Points);
        Assert.False(timeline.IsReady);
        Assert.StartsWith("Paused", timeline.Status, StringComparison.Ordinal);

        await timeline.EnsureLoadedAsync(); // shown again
        Assert.Equal(["Save 1", "Save 2", "Save 3"], timeline.Points.Select(p => p.Title));
        Assert.True(timeline.IsReady);
        timeline.Pause(); // nothing to stop once read
        Assert.True(timeline.IsReady);
    }

    [Fact]
    public async Task An_unreadable_save_leaves_a_gap_and_is_named()
    {
        var timeline = new TimelineViewModel([("Save 1", "a"), ("Save 2", "bad"), ("Save 3", "c")], Fake);

        await timeline.EnsureLoadedAsync();

        Assert.Equal(2, timeline.Points.Count);
        Assert.Contains("Save 2: cut short", timeline.Status, StringComparison.Ordinal);
        Assert.Equal([false, true], timeline.Charts[0].Points.Select(p => p.AfterGap)); // no line across Save 2
    }

    [Fact]
    public async Task No_line_crosses_an_unreadable_save_when_play_time_and_save_order_differ()
    {
        // Save order: a (1 h), c (3 h), bad, b (2 h): the player reloaded save a and played on.
        // In play-time order the line runs a, b, c. The unreadable save was made after a and c and
        // before b, so its play time could fall in either step: no line is drawn across it.
        var timeline = new TimelineViewModel([("Save 1", "a"), ("Save 3", "c"), ("Save X", "bad"), ("Save 2", "b")], Fake);

        await timeline.EnsureLoadedAsync();

        Assert.Equal(["Save 1", "Save 2", "Save 3"], timeline.Points.Select(p => p.Title));
        Assert.Equal([false, true, true], timeline.Points.Select(p => p.AfterGap));
    }

    [Fact]
    public async Task A_statistic_the_save_leaves_out_is_zero_but_a_missing_skill_is_a_gap()
    {
        // The save omits statistics whose value is 0; skills are absent only when unreadable.
        TimelinePoint Read(string path, string title)
        {
            var n = path[0] - 'a' + 1;
            var values = new Dictionary<string, double>(StringComparer.Ordinal) { ["Level"] = n };
            if (n != 1)
            {
                values["Dungeons Cleared"] = n;
            }

            if (n != 2)
            {
                values["Destruction"] = 10 * n;
            }

            return new TimelinePoint(title, n, "", n, "", "", values) { Statistics = values.Keys.Where(k => k == "Dungeons Cleared").ToHashSet() };
        }

        var timeline = new TimelineViewModel([("Save 1", "a"), ("Save 2", "b"), ("Save 3", "c")], Read);
        await timeline.EnsureLoadedAsync();
        timeline.Options.Single(o => o.Name == "Dungeons Cleared").IsSelected = true;
        timeline.Options.Single(o => o.Name == "Destruction").IsSelected = true;

        var dungeons = timeline.Charts.Single(c => c.Name == "Dungeons Cleared");
        Assert.Equal([0.0, 2, 3], dungeons.Points.Select(p => p.Value));
        var destruction = timeline.Charts.Single(c => c.Name == "Destruction");
        Assert.Equal(["Save 1", "Save 3"], destruction.Points.Select(p => p.Save));
        Assert.True(destruction.Points[1].AfterGap);
    }

    [Theory]
    [InlineData(10, 600, 1)]
    [InlineData(40, 600, 5)]
    [InlineData(500, 600, 50)]
    [InlineData(500, 300, 100)]
    public void Axis_labels_are_spaced_by_the_plot_width(double hours, double width, double step) =>
        Assert.Equal(step, Views.LineChart.TickStep(hours, width));

    [Fact]
    public void Every_value_is_listed_as_text() =>
        Assert.Equal($"Save 2, {1.5.ToString("0.0", CultureInfo.CurrentCulture)} h: {Formats.Number(1200.0)}", new ChartPoint(1.5, 1200, "Save 2").Text);

    [Fact]
    public async Task One_save_is_not_a_timeline()
    {
        var timeline = new TimelineViewModel([("Save 1", "a")], Fake);

        await timeline.EnsureLoadedAsync();

        Assert.False(timeline.IsReady);
        Assert.Contains("at least two saves", timeline.Status, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("018.14.42", 18 + (14 / 60.0) + (42 / 3600.0))]
    [InlineData("000.30.00", 0.5)]
    [InlineData("garbled", 0)]
    public void Play_time_reads_as_hours(string header, double hours) =>
        Assert.Equal(hours, TimelinePoint.PlayedHours(header), 6);

    [AvaloniaFact]
    public async Task The_tab_reads_the_characters_saves_when_shown()
    {
        using var dir = new TempDir();
        var name = Path.GetFileName(Ui.Save7);
        var older = dir.File(name.Replace("Save7_", "Quicksave0_", StringComparison.Ordinal));
        File.Copy(Ui.Save7, dir.File(name));
        File.Copy(Ui.Save7, older);
        Ui.MoveHeaderTime(older, TimeSpan.FromMinutes(-1));
        var (window, vm) = await Ui.OpenAsync(dir.Path);

        Ui.SelectTab(window, "Timeline");
        await vm.Details!.Timeline.EnsureLoadedAsync();
        Ui.Settle();

        Assert.Equal(2, Ui.Find<ItemsControl>(window, "TimelineSaves").ItemCount);
        Assert.Equal(4, Ui.Find<ItemsControl>(window, "TimelineCharts").ItemCount);
        Assert.Contains(vm.Details.Timeline.Points, p => p.Title == "Quicksave");

        // Another save of the same character shares the Timeline: nothing is read again.
        var timeline = vm.Details.Timeline;
        vm.SelectedSave = vm.SelectedCharacter!.Saves[1];
        await vm.PendingLoad;
        Assert.Same(timeline, vm.Details!.Timeline);
    }

    private static TimelinePoint Fake(string path, string title)
    {
        if (path == "bad")
        {
            throw new InvalidOperationException("cut short");
        }

        var n = path[0] - 'a' + 1;
        return new TimelinePoint(title, n, "", n, "Whiterun", "", new Dictionary<string, double>
        {
            ["Level"] = n,
            ["Gold carried"] = 100 * n,
            ["Destruction"] = 10 + (10 * n),
        });
    }
}

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.Tests;

/// <summary>The Changes tab: a save compared with the one its character made before it.</summary>
public class ChangesTests
{
    [AvaloniaFact]
    public async Task A_save_is_compared_with_the_characters_previous_save()
    {
        // Save 7 copied twice, the copy made a minute earlier: the newer one is compared with it.
        using var dir = new TempDir();
        var name = Path.GetFileName(Ui.Save7);
        var older = dir.File(name.Replace("Save7_", "Quicksave0_", StringComparison.Ordinal));
        File.Copy(Ui.Save7, dir.File(name));
        File.Copy(Ui.Save7, older);
        Ui.MoveHeaderTime(older, TimeSpan.FromMinutes(-1));

        var (window, vm) = await Ui.OpenAsync(dir.Path);
        Ui.SelectTab(window, "Changes");

        Assert.Equal("Save 7", vm.SelectedSave?.Title);
        var changes = vm.Details!.Changes;
        Assert.Equal("Changes since Quicksave", changes.Heading);
        Assert.Equal("Changes since Quicksave", Ui.Find<TextBlock>(window, "ChangesHeading").Text);

        // The same save: only the play time line, and every other block says "No change".
        var character = changes.Blocks[0];
        Assert.Equal("Time played", Assert.Single(character.Rows).Label);
        Assert.All(changes.Blocks.Skip(1), b => Assert.False(b.HasRows));
    }

    [AvaloniaFact]
    public async Task The_oldest_save_has_nothing_to_compare_with()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        Ui.SelectTab(window, "Changes");

        Assert.Empty(vm.Details!.Changes.Blocks);
        Assert.Contains("oldest save", Ui.Find<TextBlock>(window, "ChangesNote").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Differences_are_listed_by_kind()
    {
        var saved = new ExplorerData(new Gold()).Read(Ui.Save7);
        var player = saved.Player!;
        var alchemy = player.SkillsBase["Alchemy"];
        var ingredient = saved.IngredientsKnown.First(i => i.Mask == 1);
        var before = saved with
        {
            IngredientsKnown = [.. saved.IngredientsKnown.Select(i => i == ingredient ? i with { Mask = 0 } : i)], // the first effect was not known before
        };
        var now = saved with
        {
            Header = saved.Header with { Level = saved.Header.Level + 1 },
            Player = player with
            {
                SkillsBase = new Dictionary<string, long>(player.SkillsBase) { ["Alchemy"] = alchemy + 2 },
                Perks = [.. player.Perks, "Alchemist 1"],
            },
            Stats = new Dictionary<string, long>(saved.Stats) { ["Dungeons Cleared"] = saved.Stats["Dungeons Cleared"] + 1 },
            LocationsCleared = [.. saved.LocationsCleared, "Bleakwind Basin"],
            Inventory = [.. saved.Inventory.Select(x => x.Id == "0000000F" ? x with { Count = x.Count - 100 } : x)],
        };

        var changes = ChangesViewModel.Compare(now, before, "Save 6");
        ChangeRow Row(string block, string label) =>
            changes.Blocks.Single(b => b.Title.StartsWith(block, StringComparison.Ordinal)).Rows.Single(r => r.Label == label);

        Assert.Equal("Changes since Save 6", changes.Heading);
        Assert.True(Row("Character", "Level").IsUp);
        Assert.Equal($"{alchemy} → {alchemy + 2}", Row("Character", "Alchemy").Value);
        Assert.Equal("+1", Row("Statistics", "Dungeons Cleared").Value);
        Assert.Equal("cleared", Row("Places", "Bleakwind Basin").Value);
        Assert.Equal("new perk", Row("Perks", "Alchemist 1").Value);
        Assert.Equal("-100", Row("Inventory", "Test Coins").Value);
        Assert.True(Row("Inventory", "Test Coins").IsDown);
        Assert.Equal(ingredient.Effects[0].Name, Row("Ingredient", ingredient.Name).Value);
    }

    [Fact]
    public void Perks_are_not_compared_when_either_player_state_is_unreadable()
    {
        var now = new ExplorerData().Read(Ui.Save7);
        var before = now with { Player = null, PlayerStateError = "process head kind 0" };

        var perks = ChangesViewModel.Compare(now, before, "Save 6").Blocks.Single(b => b.Title == "Perks and spells");

        Assert.Empty(perks.Rows); // not every perk listed as new
        Assert.Contains("earlier save", perks.EmptyText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_requests_for_the_same_file_share_one_build()
    {
        using var dir = new TempDir();
        var path = dir.File("a.ess");
        File.WriteAllBytes(path, [1]);
        var cache = new Services.RecordCache<object>(2, new Services.FolderSaves(dir.Path).Stamp);
        var builds = 0;
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        object Build(string p)
        {
            Interlocked.Increment(ref builds);
            started.Set();
            release.Wait();
            return new object();
        }

        var first = Task.Run(() => cache.GetOrAdd(path, Build));
        started.Wait(TestContext.Current.CancellationToken);
        var second = Task.Run(() => cache.GetOrAdd(path, Build));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        release.Set();

        Assert.Same(await first, await second);
        Assert.Equal(1, builds);
    }

    [Fact]
    public void A_failed_build_is_not_kept()
    {
        using var dir = new TempDir();
        var path = dir.File("a.ess");
        File.WriteAllBytes(path, [1]);
        var cache = new Services.RecordCache<object>(2, new Services.FolderSaves(dir.Path).Stamp);

        Assert.Throws<InvalidOperationException>(() => cache.GetOrAdd(path, _ => throw new InvalidOperationException("bad")));
        Assert.NotNull(cache.GetOrAdd(path, _ => new object()));
    }

    [Fact]
    public void Records_are_reused_until_the_file_changes()
    {
        using var dir = new TempDir();
        var path = dir.File("a.ess");
        File.WriteAllBytes(path, [1, 2, 3]);
        var cache = new Services.RecordCache<object>(2, new Services.FolderSaves(dir.Path).Stamp);
        var builds = 0;
        object Build(string p)
        {
            builds++;
            return new object();
        }

        var first = cache.GetOrAdd(path, Build);
        Assert.Same(first, cache.GetOrAdd(path, Build));
        Assert.Equal(1, builds);

        File.WriteAllBytes(path, [1, 2, 3, 4]); // another size: read again
        Assert.NotSame(first, cache.GetOrAdd(path, Build));
        Assert.Equal(2, builds);
    }

    private sealed class Gold : IFormNames
    {
        public string? Name(uint formId) => formId == 0x0000000F ? "Test Coins" : null;
    }
}

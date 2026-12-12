using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.Tests;

/// <summary>The Alchemy, Books and World tabs over the test saves.</summary>
public class ExplorerTabsTests
{
    private const string Aldric = "Aldric Delarue";

    [AvaloniaFact]
    public async Task Inferred_sections_carry_one_mark_instead_of_words_in_brackets()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        Ui.SelectTab(window, "World");

        // Save 7 has map markers and crime records (word walls need location names, so a Data folder): each heading is followed by the mark, not "(inferred)".
        var headings = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("h2") && t.IsEffectivelyVisible).ToList();
        Assert.DoesNotContain(headings, h => h.Text!.Contains('(', StringComparison.Ordinal));
        var marks = window.GetVisualDescendants().OfType<Views.InferredMark>().Where(m => m.IsEffectivelyVisible).ToList();
        Assert.True(marks.Count >= 2);
        Assert.All(marks, m => Assert.Equal("Inferred", Avalonia.Automation.AutomationProperties.GetName(m)));

        // The status bar explains the mark once.
        Assert.True(Ui.Find<TextBlock>(window, "InferredKey").IsEffectivelyVisible);
        var record = new Core.Explorer.ExplorerData().Read(Ui.Save7);
        Assert.Contains(ChangesViewModel.Compare(record, record, "Save 7").Blocks, b => b.Title == "Quests" && b.Inferred);
        Assert.NotNull(vm.Details);
    }

    [AvaloniaFact]
    public async Task Books_filter_by_search_and_by_skill_book()
    {
        using var game = new TestGame();
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves, dataFolder: game.Path);
        var books = vm.Details!.Books;
        var stats = new Core.Explorer.ExplorerData().Read(Ui.Save7).Stats;
        Ui.SelectTab(window, "Books");

        // The game's own statistic counts the skill books read (Save 7: 23).
        books.SkillBooksOnly = true;
        Ui.Settle();
        Assert.All(books.Rows, b => Assert.True(b.SkillBook));
        Assert.Equal(stats["Skill Books Read"], books.Rows.Count);
        Assert.Equal(books.Rows.Count, Ui.Find<ListBox>(window, "BookList").ItemCount);

        books.SkillBooksOnly = false;
        books.Search = "2920";
        Ui.Settle();
        Assert.NotEmpty(books.Rows);
        Assert.All(books.Rows, b => Assert.Contains("2920", b.Title, StringComparison.Ordinal));

        // Named titles before bare form IDs.
        books.Search = "";
        var order = books.Rows.Select(b => b.Unnamed).ToList();
        Assert.Equal(order.Order(), order);
        Assert.Contains(true, order);
    }

    [AvaloniaFact]
    public async Task Alchemy_effect_filter_marks_the_matching_effect()
    {
        using var game = new TestGame(); // names one ingredient's effects, Test Effect D among them
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves, dataFolder: game.Path);
        var alchemy = vm.Details!.Alchemy;
        var all = alchemy.Rows.Count;
        Ui.SelectTab(window, "Alchemy");

        alchemy.EffectFilter = "Test Effect D";
        Ui.Settle();

        Assert.InRange(alchemy.Rows.Count, 1, all - 1);
        Assert.All(alchemy.Rows, r => Assert.Single(r.Effects, e => e.Match && e.Name == "Test Effect D"));
        Assert.Contains(alchemy.Rows, r => r.Effects.Any(e => e.Known));
        Assert.Contains(alchemy.Rows, r => r.Effects.Any(e => !e.Known));
        Assert.StartsWith($"Made by {Aldric}: potions (", alchemy.MadeTitle, StringComparison.Ordinal);

        // A combo box clearing its selection means no filter.
        alchemy.EffectFilter = null!;
        Assert.Equal(all, alchemy.Rows.Count);
        Assert.False(Ui.Find<ContentControl>(window, "NoAlchemyText").IsVisible);

        // The chips carry their state in their automation name, so keyboard users must reach them.
        Ui.Settle();
        var chips = Ui.Find<ListBox>(window, "IngredientList").GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("chip")).ToList();
        Assert.NotEmpty(chips);
        Assert.All(chips, c => Assert.True(c.Focusable));
    }

    [AvaloniaFact]
    public async Task A_new_character_has_empty_alchemy_and_books_and_a_world_tab_without_records()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        vm.SelectedCharacter = vm.Characters[1]; // the Prisoner's first save
        await vm.PendingLoad;
        Ui.Settle();

        Ui.SelectTab(window, "Alchemy");
        Assert.True(Ui.Find<ContentControl>(window, "NoAlchemyText").IsVisible);
        Ui.SelectTab(window, "Books");
        Assert.True(Ui.Find<ContentControl>(window, "NoBooksText").IsVisible);
        Ui.SelectTab(window, "World");
        Assert.False(Ui.Find<StackPanel>(window, "ClearedSection").IsVisible);
        Assert.False(Ui.Find<StackPanel>(window, "CrimeSection").IsVisible);
    }

    [AvaloniaFact]
    public async Task World_shows_cleared_locations_word_walls_and_crime()
    {
        using var game = new TestGame();
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves, dataFolder: game.Path);
        var world = vm.Details!.World;
        Ui.SelectTab(window, "World");

        // Bleak Falls Barrow holds the Unrelenting Force wall (UESP, Skyrim:Word_Wall).
        Assert.Contains(world.Cleared.Named, c => c.Text == "Bleak Falls Barrow");
        Assert.Contains(world.WordWalls, w => w.Label == "Bleak Falls Barrow" && w.Value == "Unrelenting Force");
        Assert.True(Ui.Find<StackPanel>(window, "CrimeSection").IsVisible);
        Assert.Contains(world.Plugins.Named, c => c.Text == "Skyrim.esm");
    }

    [Theory]
    [InlineData("Resist Fire", 13, 60, "Resist Fire 13 for 60 s")]
    [InlineData("Fortify Restoration", 1, 0, "Fortify Restoration 1")]
    [InlineData("Damage Magicka", 2.5, 0, "Damage Magicka 2.5")]
    public void Player_made_effects_show_magnitude_and_duration(string name, double magnitude, long duration, string shown) =>
        Assert.Equal(shown, Formats.Effect(new MadeEffect(name, magnitude, duration)));

    [Theory]
    [InlineData("018.14.42", "18 h 14 min")]
    [InlineData("120.05.00", "120 h 05 min")]
    [InlineData("garbled", "garbled")]
    public void Play_time_shows_hours_and_minutes(string header, string shown) =>
        Assert.Equal(shown, Formats.PlayTime(PlayTime.Parse(header), header));

    [Theory]
    [InlineData("ModPerk (editor ID)", true)]
    [InlineData("ModPerk (editor ID) r2", true)] // a ranked perk shown by its editor ID
    [InlineData("0A000D62", true)]
    [InlineData("0401CAEA r2", true)] // a ranked perk with no name
    [InlineData("Player-made potion: Restore Health 20, ModEffect (editor ID)", false)] // a label, not an unnamed record
    [InlineData("Augmented Flames r2", false)]
    [InlineData("Iron Sword", false)]
    public void Entries_without_a_name_are_marked(string shown, bool unnamed) =>
        Assert.Equal(unnamed, Formats.HasNoName(shown));
}

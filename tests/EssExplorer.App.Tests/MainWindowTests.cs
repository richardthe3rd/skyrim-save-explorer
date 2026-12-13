using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.Tests;

/// <summary>The main window driven headlessly over real saves (testdata/saves).</summary>
public class MainWindowTests
{
    [AvaloniaFact]
    public async Task Characters_are_listed_by_most_recent_save_and_the_newest_save_is_shown()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);

        // testdata holds Aldric's Save 7 (27 Nov) and the Prisoner's Save 1 (1 Nov): two characters.
        Assert.Equal(["Aldric Delarue", "Prisoner"], vm.Characters.Select(c => c.Name));
        Assert.Equal("Aldric Delarue", Ui.Find<TextBlock>(window, "CharacterName").Text);
        Assert.Same(vm.SelectedSave, Ui.Find<ListBox>(window, "SaveList").SelectedItem);
        Assert.Equal("Save 7", vm.SelectedSave?.Title);
        Assert.Equal("Aldric Delarue, level 13 Breton", vm.Details?.Title);
        Assert.False(Ui.Find<Border>(window, "ErrorBox").IsVisible);
    }

    [AvaloniaFact]
    public async Task The_window_carries_the_app_icon()
    {
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves);

        Assert.NotNull(window.Icon);
    }

    [AvaloniaFact]
    public async Task Ctrl_F_puts_the_caret_in_the_shown_tabs_search_box()
    {
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves);
        Ui.Find<TabControl>(window, "Tabs").SelectedIndex = 3; // Inventory
        Ui.Settle();

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Ui.Settle();

        Assert.True(Ui.Find<TextBox>(window, "InventorySearchBox").IsFocused);
    }

    [AvaloniaFact]
    public async Task Ctrl_Tab_steps_through_the_sections_and_wraps()
    {
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves);
        var tabs = Ui.Find<TabControl>(window, "Tabs");
        Assert.Equal(0, tabs.SelectedIndex);

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Equal(1, tabs.SelectedIndex);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(tabs.ItemCount - 1, tabs.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task Health_Magicka_and_Stamina_bars_take_the_games_colours()
    {
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves);

        var bars = window.GetVisualDescendants().OfType<ProgressBar>()
            .Where(b => b.Classes.Contains("health") || b.Classes.Contains("magicka") || b.Classes.Contains("stamina"))
            .ToDictionary(b => AutomationProperties.GetName(b)!, b => ((ISolidColorBrush)b.Foreground!).Color);

        Assert.Equal(["Health", "Magicka", "Stamina"], bars.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(3, bars.Values.Distinct().Count());
        Assert.True(bars["Health"].R > bars["Health"].B && bars["Magicka"].B > bars["Magicka"].R && bars["Stamina"].G > bars["Stamina"].R);
    }

    [AvaloniaFact]
    public async Task Picking_another_character_decodes_its_newest_save()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);

        var list = Ui.OpenCharacterPicker(window);
        Assert.Equal(0, list.SelectedIndex);
        list.SelectedIndex = 1;
        await vm.PendingLoad;
        Ui.Settle();

        Assert.False(Ui.Find<Button>(window, "CharacterButton").Flyout!.IsOpen); // picking closes the picker
        Assert.Equal("Prisoner", vm.Details?.Name);
        Assert.Equal("Prisoner", Ui.Find<TextBlock>(window, "CharacterName").Text);
        Assert.StartsWith("Prisoner, level 1", vm.Details?.Title, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Saves_of_one_character_are_grouped_by_the_id_in_the_file_name()
    {
        // Two copies of Save 7 under different save names share character ID 9CA29144: one character, two saves.
        using var dir = new TempDir();
        var name = Path.GetFileName(Ui.Save7);
        File.Copy(Ui.Save7, dir.File(name));
        File.Copy(Ui.Save7, dir.File(name.Replace("Save7_", "Quicksave0_", StringComparison.Ordinal)));

        var (_, vm) = await Ui.OpenAsync(dir.Path);

        var character = Assert.Single(vm.Characters);
        Assert.Equal(2, character.Saves.Count);
    }

    [AvaloniaFact]
    public async Task A_save_that_fails_to_decode_shows_the_error_instead_of_details()
    {
        // Keep the header and screenshot (so it is listed) and cut the body short.
        using var dir = new TempDir();
        var cancel = TestContext.Current.CancellationToken;
        var blob = await File.ReadAllBytesAsync(Ui.Save7, cancel);
        await File.WriteAllBytesAsync(dir.File(Path.GetFileName(Ui.Save7)), blob[..(blob.Length / 2)], cancel);

        var (window, vm) = await Ui.OpenAsync(dir.Path);

        Assert.Single(vm.Characters);
        Assert.Null(vm.Details);
        Assert.True(Ui.Find<Border>(window, "ErrorBox").IsVisible);
        Assert.Contains("could not be read", vm.DetailsError, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Files_that_are_not_saves_are_counted_but_not_listed()
    {
        using var dir = new TempDir();
        File.Copy(Ui.Save7, dir.File(Path.GetFileName(Ui.Save7)));
        await File.WriteAllTextAsync(dir.File("notes.ess"), "not a save", TestContext.Current.CancellationToken);

        var (window, vm) = await Ui.OpenAsync(dir.Path);

        Assert.Single(vm.Characters);
        Assert.Equal("notes.ess", Path.GetFileName(Assert.Single(vm.Unreadable).Path));
        Assert.Contains("(1 unreadable)", Ui.Find<TextBlock>(window, "StatusText").Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task An_empty_or_missing_saves_folder_says_where_it_looked()
    {
        using var dir = new TempDir();
        var missing = Path.Combine(dir.Path, "Saves");

        var (_, vm) = await Ui.OpenAsync(missing);

        Assert.Empty(vm.Characters);
        Assert.True(vm.ShowPlaceholder);
        Assert.Contains(missing, vm.Placeholder, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Opening_a_file_outside_the_saves_folder_shows_it()
    {
        using var empty = new TempDir();
        var (window, vm) = await Ui.OpenAsync(empty.Path);

        await vm.OpenFileAsync(Ui.Save7);
        Ui.Settle();

        Assert.Equal("Aldric Delarue, level 13 Breton", vm.Details?.Title);
        Assert.Equal("Aldric Delarue", Ui.Find<TextBlock>(window, "CharacterName").Text); // the button names the save's character
    }

    [AvaloniaFact]
    public async Task Clicking_a_column_header_sorts_the_inventory_then_reverses_then_restores()
    {
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;
        var original = d.Inventory.ToList();

        // Sorting is within each of the game's groups, as in the game.
        List<long> FirstGroupCounts() => [.. d.Inventory.GroupBy(x => x.Info?.Group).First().Select(x => x.Count)];

        d.InventoryCountColumn.SortCommand.Execute(null); // counts: largest first
        Assert.True(d.InventoryCountColumn.IsDescending);
        Assert.Equal(FirstGroupCounts().OrderDescending(), FirstGroupCounts());
        Assert.Equal("Count, sorted descending", d.InventoryCountColumn.SortLabel);

        d.InventoryCountColumn.SortCommand.Execute(null);
        Assert.Equal(FirstGroupCounts().Order(), FirstGroupCounts());

        d.InventoryItemColumn.SortCommand.Execute(null); // another column clears this one
        Assert.Null(d.InventoryCountColumn.Ascending);
        Assert.True(d.InventoryItemColumn.IsAscending);

        d.InventoryItemColumn.SortCommand.Execute(null);
        d.InventoryItemColumn.SortCommand.Execute(null); // third click: the table's own order
        Assert.Null(d.InventoryItemColumn.Ascending);
        Assert.Equal(original, d.Inventory);
    }

    [AvaloniaFact]
    public async Task Empty_lists_say_why_and_the_journal_offers_every_quest_without_names()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;
        Ui.SelectTab(window, "Quests");

        // No Data folder, so no quest names: the journal is empty, says why, and offers every record instead.
        Assert.Empty(d.Quests);
        Assert.Equal("The journal needs quest names", d.QuestsEmpty?.Title);
        Assert.True(d.CanShowAllQuests);
        Assert.True(Ui.Find<StackPanel>(window, "QuestsEmptyPanel").IsVisible);
        Ui.Find<Button>(window, "ShowAllQuestsButton").Command!.Execute(null);
        Ui.Settle();
        Assert.NotEmpty(d.Quests);
        Assert.Null(d.QuestsEmpty);
        Assert.False(Ui.Find<StackPanel>(window, "QuestsEmptyPanel").IsVisible);

        // A search that finds nothing says so, and offers nothing else.
        d.QuestSearch = "no such quest";
        Assert.Equal("No matches", d.QuestsEmpty?.Title);
        Assert.False(d.CanShowAllQuests);
        d.InventorySearch = "no such item";
        Assert.Equal("No matches", d.InventoryEmpty?.Title);
        d.StatSearch = "no such statistic";
        Assert.Equal("No matches", d.StatsEmpty?.Title);
    }

    [AvaloniaFact]
    public async Task Quests_and_books_sort_by_a_clicked_column()
    {
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;
        d.QuestFilter = SaveDetailsViewModel.QuestFilters[^1]; // all quest records
        var original = d.Quests.ToList();

        d.QuestStagesDoneColumn.SortCommand.Execute(null); // most stages done first
        Assert.True(d.QuestStagesDoneColumn.IsDescending);
        Assert.Equal(d.Quests.Select(q => q.StagesDoneCount).OrderDescending(), d.Quests.Select(q => q.StagesDoneCount));

        d.QuestFormIdColumn.SortCommand.Execute(null); // another column clears this one
        Assert.Null(d.QuestStagesDoneColumn.Ascending);
        Assert.Equal(d.Quests.Select(q => q.FormId).Order(StringComparer.CurrentCultureIgnoreCase), d.Quests.Select(q => q.FormId));

        d.QuestFormIdColumn.SortCommand.Execute(null);
        d.QuestFormIdColumn.SortCommand.Execute(null); // third click: the table's own order
        Assert.Equal(original, d.Quests);

        var books = d.Books;
        var own = books.Rows.ToList();
        books.FormIdColumn.SortCommand.Execute(null);
        books.FormIdColumn.SortCommand.Execute(null); // descending
        Assert.Equal(books.Rows.Select(b => b.FormId).OrderDescending(StringComparer.CurrentCultureIgnoreCase), books.Rows.Select(b => b.FormId));
        books.FormIdColumn.SortCommand.Execute(null);
        Assert.Equal(own, books.Rows);

        // A skill book is marked by a small arrow, and said in words to a screen reader.
        var skill = books.Rows.First(b => b.SkillBook);
        Assert.Equal($"{skill.Title}, skill book", skill.AccessibleTitle);
    }

    [AvaloniaFact]
    public async Task The_inventory_is_grouped_as_in_the_game_with_weight_and_value_where_known()
    {
        using var game = new TestGame(); // a ring, a dagger, gold and an ingredient, with values and weights
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves, dataFolder: game.Path);
        var d = vm.Details!;

        var headings = d.InventoryView.OfType<InventoryGroupRow>().Select(h => h.Title).ToList();
        Assert.Contains("Apparel", headings);
        Assert.Contains("Ingredients", headings);
        Assert.Contains("Not known", headings); // the items the test plugin does not hold
        Assert.Equal(headings.Distinct(), headings);
        var known = headings.Where(h => h != "Not known").Select(Enum.Parse<ItemGroup>).ToList();
        Assert.Equal(known.Order(), known); // in the game's order
        Assert.NotEqual("", Assert.Single(d.Inventory, r => r.FormId == "0001397E").WeightText);
        Assert.Equal(d.Inventory.Count, d.InventoryView.OfType<InventoryRow>().Count());
    }

    [AvaloniaFact]
    public async Task Without_a_Data_folder_only_player_made_potions_have_a_group_and_nothing_has_a_weight()
    {
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;

        // The save itself lists the player's own potions, so they still go under Potions; the rest is not known.
        Assert.Equal(["Potions", "Not known"], d.InventoryView.OfType<InventoryGroupRow>().Select(h => h.Title));
        Assert.All(d.Inventory, r => Assert.Equal("", r.WeightText));
    }

    [AvaloniaFact]
    public async Task Player_made_potions_are_grouped_under_potions()
    {
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;

        // The save lists the player's own potions (created forms, FF prefix); the game shows them under Potions.
        var made = d.Inventory.Where(r => r.FormId.StartsWith("FF", StringComparison.Ordinal) && r.Item.StartsWith("Player-made potion", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(made);
        Assert.All(made, r => Assert.Equal(ItemGroup.Potions, r.Info?.Group));
    }

    [AvaloniaFact]
    public async Task Statistics_are_grouped_in_the_games_categories()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;
        Ui.SelectTab(window, "Stats");

        // UESP (Misc Stats): Locations Discovered is General, Quests Completed is Quest, Potions Mixed is Crafting.
        string GroupOf(string stat) => d.Stats.Single(g => g.Rows.Any(r => r.Label == stat)).Title;
        Assert.Equal("General", GroupOf("Locations Discovered"));
        Assert.Equal("Quests", GroupOf("Quests Completed"));
        Assert.Equal("Crafting", GroupOf("Potions Mixed"));
        Assert.Equal("General", d.Stats[0].Title);

        d.StatSearch = "potions";
        Ui.Settle();
        Assert.All(d.Stats.SelectMany(g => g.Rows), r => Assert.Contains("Potions", r.Label, StringComparison.Ordinal));
        Assert.NotEmpty(d.Stats);
    }

    [AvaloniaFact]
    public async Task Inventory_search_filters_the_list()
    {
        using var game = new TestGame(); // names a dagger
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves, dataFolder: game.Path);
        var details = vm.Details!;
        var all = details.Inventory.Count;

        details.InventorySearch = "dagger";
        Ui.Settle();

        var list = Ui.Find<ListBox>(window, "InventoryList");
        Assert.InRange(details.Inventory.Count, 1, all - 1);
        Assert.All(details.Inventory, r => Assert.Contains("dagger", r.Item, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(details.InventoryView.Count, list.ItemCount);
    }

    [AvaloniaFact]
    public async Task Switching_saves_on_the_inventory_tab_keeps_the_inventory()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        Ui.SelectTab(window, "Inventory");

        vm.SelectedCharacter = vm.Characters[1];
        await vm.PendingLoad;
        Ui.Settle();
        vm.SelectedCharacter = vm.Characters[0];
        await vm.PendingLoad;
        Ui.Settle();

        Assert.Equal("Aldric Delarue", vm.Details?.Name);
        Assert.NotEmpty(vm.Details!.Inventory);
        Assert.Equal(vm.Details.InventoryView.Count, Ui.Find<ListBox>(window, "InventoryList").ItemCount);
    }

    [AvaloniaFact]
    public async Task Changing_to_an_empty_folder_clears_the_shown_save()
    {
        using var empty = new TempDir();
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);

        await vm.ChangeSavesFolderAsync(empty.Path);

        Assert.Null(vm.Details);
        Assert.True(vm.ShowPlaceholder);
    }

    [AvaloniaFact]
    public async Task The_save_strip_runs_oldest_to_newest_and_steps_through_the_saves()
    {
        // Save 7 and two copies made one and two days earlier: one character, three saves.
        using var dir = new TempDir();
        var name = Path.GetFileName(Ui.Save7);
        File.Copy(Ui.Save7, dir.File(name));
        var quick = dir.File(name.Replace("Save7_", "Quicksave0_", StringComparison.Ordinal));
        var auto = dir.File(name.Replace("Save7_", "Autosave1_", StringComparison.Ordinal));
        File.Copy(Ui.Save7, quick);
        File.Copy(Ui.Save7, auto);
        Ui.MoveHeaderTime(quick, TimeSpan.FromDays(-1));
        Ui.MoveHeaderTime(auto, TimeSpan.FromDays(-2));

        var (window, vm) = await Ui.OpenAsync(dir.Path);
        var strip = Ui.Find<ListBox>(window, "SaveList");

        Assert.Equal(["Autosave 1", "Quicksave", "Save 7"], vm.SelectedCharacter!.History.Select(s => s.Title));
        Assert.Equal(3, strip.ItemCount);
        Assert.Equal(2, strip.SelectedIndex); // the newest, on the right
        Assert.False(vm.NewerSaveCommand.CanExecute(null));

        vm.OlderSaveCommand.Execute(null);
        await vm.PendingLoad;
        Ui.Settle();
        Assert.Equal("Quicksave", vm.SelectedSave?.Title);
        Assert.Equal(1, strip.SelectedIndex);
        Assert.Equal(quick, vm.Details?.Path);

        vm.OlderSaveCommand.Execute(null);
        await vm.PendingLoad;
        Assert.Equal("Autosave 1", vm.SelectedSave?.Title);
        Assert.False(vm.OlderSaveCommand.CanExecute(null));

        strip.SelectedIndex = 2;
        await vm.PendingLoad;
        Assert.Equal("Save 7", vm.SelectedSave?.Title);
        Assert.True(vm.OlderSaveCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task The_save_strip_is_empty_for_a_file_opened_on_its_own()
    {
        using var empty = new TempDir();
        var (window, vm) = await Ui.OpenAsync(empty.Path);
        Assert.Equal("No characters", Ui.Find<TextBlock>(window, "CharacterName").Text);
        Assert.False(Ui.Find<Button>(window, "CharacterButton").IsEnabled);

        await vm.OpenFileAsync(Ui.Save7);
        Ui.Settle();

        Assert.Equal(0, Ui.Find<ListBox>(window, "SaveList").ItemCount);
        Assert.False(vm.OlderSaveCommand.CanExecute(null));
        Assert.False(vm.NewerSaveCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Theme_choice_applies_and_is_remembered()
    {
        using var dir = new TempDir();
        var settings = new AppSettings { FilePath = dir.File("settings.json") };
        var vm = new MainWindowViewModel(settings, new FixedLocator(dir.Path));
        var window = new Views.MainWindow { DataContext = vm };
        window.Show();
        try
        {
            vm.SetThemeCommand.Execute("Dark");
            Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, Avalonia.Application.Current!.ActualThemeVariant);
            Assert.Equal("Dark", AppSettings.Load(settings.FilePath).Theme);
            Assert.True(new MainWindowViewModel(AppSettings.Load(settings.FilePath), new FixedLocator(dir.Path)).IsDarkTheme);
        }
        finally
        {
            vm.SetThemeCommand.Execute("System");
        }

        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Refreshing_keeps_the_save_shown()
    {
        // Save 7 and a copy made a day earlier: the older save is shown, then F5.
        using var dir = new TempDir();
        var name = Path.GetFileName(Ui.Save7);
        File.Copy(Ui.Save7, dir.File(name));
        var older = dir.File(name.Replace("Save7_", "Quicksave0_", StringComparison.Ordinal));
        File.Copy(Ui.Save7, older);
        Ui.MoveHeaderTime(older, TimeSpan.FromDays(-1));
        var (_, vm) = await Ui.OpenAsync(dir.Path);
        vm.SelectedSave = vm.SelectedCharacter!.Saves[1];
        await vm.PendingLoad;
        Assert.Equal(older, vm.Details!.Path);

        await vm.RefreshAsync();
        await vm.PendingLoad;

        Assert.Equal(older, vm.SelectedSave?.Path);
        Assert.Equal(older, vm.Details!.Path);
    }

    [AvaloniaFact]
    public async Task Refreshing_an_empty_folder_clears_a_file_opened_from_elsewhere()
    {
        using var empty = new TempDir();
        var (_, vm) = await Ui.OpenAsync(empty.Path);
        await vm.OpenFileAsync(Ui.Save7);
        Assert.NotNull(vm.Details);

        await vm.RefreshAsync();

        Assert.Null(vm.Details);
        Assert.True(vm.ShowPlaceholder);
    }

    [AvaloniaFact]
    public async Task Only_the_latest_refresh_is_applied()
    {
        using var empty = new TempDir();
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(Ui.TestSaves));

        var first = vm.RefreshAsync(); // the test saves
        vm.SavesFolder = empty.Path;
        var second = vm.RefreshAsync(); // the empty folder
        await Task.WhenAll(first, second);

        Assert.Empty(vm.Characters);
    }

    [AvaloniaFact]
    public async Task Unnamed_ids_come_after_named_entries()
    {
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var d = vm.Details!;

        // Save 7 has perks both with and without names in the tables.
        Assert.NotEmpty(d.Perks.Named);
        Assert.NotEmpty(d.Perks.Unnamed);
        Assert.All(d.Perks.Named, c => Assert.False(c.Unnamed));
        Assert.Equal($"{d.Perks.Unnamed.Count} without a name", d.Perks.UnnamedLabel);

        // Inventory, within each of the game's groups: worn first, then named, then bare form IDs.
        foreach (var group in d.Inventory.GroupBy(r => r.Info?.Group))
        {
            var order = group.Select(r => r.Worn ? 0 : r.Unnamed ? 2 : 1).ToList();
            Assert.Equal(order.Order(), order);
        }

        Assert.Contains(d.Inventory, r => r.Unnamed);
    }

    [AvaloniaFact]
    public async Task Sections_without_data_are_hidden_when_the_player_state_is_unreadable()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var record = new Core.Explorer.ExplorerData().Read(Ui.Save7) with { Player = null, PlayerStateError = "process head kind 0" };
        vm.Details = new SaveDetailsViewModel(record, Ui.Save7);
        Ui.Settle();

        Assert.True(Ui.Find<Border>(window, "PlayerStateBanner").IsVisible);
        foreach (var section in new[] { "PerksSection", "SpellsSection", "SkillsSection", "AttributesSection" })
        {
            Assert.False(Ui.Find<StackPanel>(window, section).IsVisible, section);
        }
    }

    [Fact]
    public void Followers_are_named_through_the_names_source()
    {
        var record = new Core.Explorer.ExplorerData().Read(Ui.Save7) with
        {
            FollowerQuestActors = new Dictionary<string, IReadOnlyList<Core.Explorer.InventoryItem>?> { ["000A2C94"] = null, ["00012345"] = null },
        };

        var none = new SaveDetailsViewModel(record, Ui.Save7);
        var named = new SaveDetailsViewModel(record, Ui.Save7, new FakeNames(0x00012345, "Faendal"));

        Assert.Equal(["Aldric Delarue", "Actor 000A2C94", "Actor 00012345"], none.Owners.Select(o => o.Name));
        Assert.Equal(["Aldric Delarue", "Actor 000A2C94", "Faendal"], named.Owners.Select(o => o.Name));
    }

    [AvaloniaTheory]
    [InlineData("Inventory", "InventoryNoteText")]
    [InlineData("Quests", "QuestNoteText")]
    [InlineData("Alchemy", "IngredientNoteText")]
    [InlineData("Books", "BookSummaryText")]
    public async Task Toolbar_notes_stay_inside_a_narrow_window(string tab, string note)
    {
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves, width: 1000);
        Ui.SelectTab(window, tab);

        var text = Ui.Find<TextBlock>(window, note);
        var right = text.TranslatePoint(new Point(text.Bounds.Width, 0), window)!.Value.X;
        Assert.True(text.IsEffectivelyVisible);
        Assert.InRange(right, 0, window.Bounds.Width);
    }

    [AvaloniaFact]
    public async Task An_owner_without_a_name_is_shown_as_an_id()
    {
        var (_, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var owned = vm.Details!.Inventory.Where(r => r.Owner.Length > 0).ToList();

        Assert.NotEmpty(owned);
        Assert.All(owned, r => Assert.Equal(ShownNames.IsFormId(r.Owner), r.OwnerUnnamed));
        Assert.Contains(owned, r => r.OwnerUnnamed);
    }

    [Fact]
    public void Quest_objectives_show_their_text_when_known_and_their_number_otherwise()
    {
        var record = new Core.Explorer.ExplorerData(new FakeNames(0x0006BC33, "Onmund's Request")).Read(Ui.Save7);

        var plain = new SaveDetailsViewModel(record, Ui.Save7);
        var named = new SaveDetailsViewModel(record, Ui.Save7, objectives: new FakeObjectives(0x0006BC33, 30, "Return to Onmund with the zxqv"));

        static QuestRow Onmund(SaveDetailsViewModel d)
        {
            d.QuestFilter = SaveDetailsViewModel.QuestFilters[^1];
            return d.Quests.Single(q => q.Name == "Onmund's Request");
        }

        Assert.Equal("Objective 10 (done)\nObjective 20 (done)\nObjective 30 (current)", Onmund(plain).Objectives);
        Assert.EndsWith("Return to Onmund with the zxqv (current)", Onmund(named).Objectives, StringComparison.Ordinal);
        named.QuestSearch = "zxqv";
        Assert.Equal(["Onmund's Request"], named.Quests.Select(q => q.Name));
    }

    private sealed class FakeObjectives(uint quest, int index, string text) : Core.Explorer.IQuestObjectives
    {
        public string? Objective(uint questId, int i) => questId == quest && i == index ? text : null;
    }

    private sealed class FakeNames(uint id, string name) : Core.Explorer.IFormNames
    {
        public string? Name(uint formId) => formId == id ? name : null;
    }

    [AvaloniaFact]
    public async Task Window_title_names_the_character_and_save()
    {
        var (window, _) = await Ui.OpenAsync(Ui.TestSaves);

        Assert.Equal("Aldric Delarue · Save 7 · Skyrim save explorer", window.Title);
    }

    [AvaloniaFact]
    public async Task Missing_game_data_offers_to_choose_the_folder()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves); // FixedLocator finds no Data folder
        Assert.True(Ui.Find<HyperlinkButton>(window, "ChooseDataLink").IsVisible);

        vm.ChangeDataFolder(Ui.TestSaves);
        Ui.Settle();

        Assert.False(Ui.Find<HyperlinkButton>(window, "ChooseDataLink").IsVisible);
    }

    [AvaloniaFact]
    public async Task Choosing_a_saves_folder_is_remembered()
    {
        using var dir = new TempDir();
        var settings = new AppSettings { FilePath = dir.File("settings.json") };
        var vm = new MainWindowViewModel(settings, new FixedLocator(dir.Path));

        await vm.ChangeSavesFolderAsync(Ui.TestSaves);

        Assert.Equal(Ui.TestSaves, AppSettings.Load(settings.FilePath).SavesFolder);
        Assert.Equal(Ui.TestSaves, new MainWindowViewModel(AppSettings.Load(settings.FilePath), new FixedLocator(dir.Path)).SavesFolder);
    }

    [AvaloniaFact]
    public async Task Window_renders_each_tab()
    {
        // Renders the window with Skia. Set ESS_SCREENSHOTS to a folder to keep the PNGs, and
        // ESS_SAVES to render another saves folder (for example a copy of the real Saves folder).
        var saves = Environment.GetEnvironmentVariable("ESS_SAVES") ?? Ui.TestSaves;
        var output = Environment.GetEnvironmentVariable("ESS_SCREENSHOTS");
        var (window, vm) = await Ui.OpenAsync(saves);
        var tabs = Ui.Find<TabControl>(window, "Tabs");
        for (var i = 0; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            Capture(window, output, $"tab{i}_{((TabItem)tabs.Items[i]!).Header}");
        }

        tabs.SelectedIndex = 0;
        for (var c = 1; c < vm.Characters.Count; c++)
        {
            vm.SelectedCharacter = vm.Characters[c];
            await vm.PendingLoad;
            Capture(window, output, $"character{c}");
        }

        vm.SelectedCharacter = vm.Characters[0];
        await vm.PendingLoad;
        CapturePicker(window, output, "characters_Light");
        vm.IsDiagnosticsOpen = true;
        Capture(window, output, "diagnostics_Light");
        vm.SetThemeCommand.Execute("Dark");
        try
        {
            Capture(window, output, "diagnostics_Dark");
            vm.IsDiagnosticsOpen = false;
            Capture(window, output, "dark");
            CapturePicker(window, output, "characters_Dark");
            for (var i = 1; i < tabs.ItemCount; i++)
            {
                tabs.SelectedIndex = i;
                Capture(window, output, $"dark_tab{i}_{((TabItem)tabs.Items[i]!).Header}");
            }

            tabs.SelectedIndex = 0;
        }
        finally
        {
            vm.SetThemeCommand.Execute("System");
        }
    }

    /// <summary>The character picker opens in a popup of its own, so capture that.</summary>
    private static void CapturePicker(Window window, string? output, string name)
    {
        var list = Ui.OpenCharacterPicker(window);
        try
        {
            Assert.True(list.IsEffectivelyVisible);
            if (TopLevel.GetTopLevel(list) is { } popup && popup != window)
            {
                popup.UpdateLayout();
                Ui.Settle();
                using var frame = popup.CaptureRenderedFrame();
                if (output is not null && frame is not null)
                {
                    frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
                }
            }
            else
            {
                Capture(window, output, name);
            }
        }
        finally
        {
            Ui.Find<Button>(window, "CharacterButton").Flyout!.Hide();
            Ui.Settle();
        }
    }

    private static void Capture(Window window, string? output, string name)
    {
        Ui.Settle();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.Equal(1400, frame.PixelSize.Width);
        if (output is not null)
        {
            Directory.CreateDirectory(output);
            frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
        }
    }
}

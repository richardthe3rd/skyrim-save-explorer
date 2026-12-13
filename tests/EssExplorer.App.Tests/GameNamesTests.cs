using System.Buffers.Binary;
using System.Text;
using Avalonia.Headless.XUnit;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Decoding;

namespace EssExplorer.App.Tests;

/// <summary>Names from the game's own plugins.</summary>
public class GameNamesTests
{
    // A plugin with one named record, laid out as UESP's Mod File Format describes:
    // record header (24 bytes) then fields (type, uint16 size, data).
    private static byte[] Plugin(uint formId, string type, string name)
    {
        static byte[] Field(string t, byte[] d) => [.. Encoding.ASCII.GetBytes(t), .. BitConverter.GetBytes((ushort)d.Length), .. d];
        static byte[] Record(string t, uint id, uint flags, byte[] data)
        {
            var head = new byte[24];
            Encoding.ASCII.GetBytes(t).CopyTo(head, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), flags);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), id);
            return [.. head, .. data];
        }

        var record = Record(type, formId, 0, [.. Field("EDID", "Test\0"u8.ToArray()), .. Field("FULL", [.. Encoding.UTF8.GetBytes(name), 0])]);
        var group = new byte[24];
        "GRUP"u8.CopyTo(group);
        BinaryPrimitives.WriteUInt32LittleEndian(group.AsSpan(4), (uint)(24 + record.Length));
        Encoding.ASCII.GetBytes(type).CopyTo(group, 8);
        return [.. Record("TES4", 0, 1, Field("HEDR", new byte[12])), .. group, .. record];
    }

    [AvaloniaFact]
    public async Task Items_are_named_from_the_games_plugins_when_the_Data_folder_is_known()
    {
        using var data = new TempDir();
        await File.WriteAllBytesAsync(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Septim"), TestContext.Current.CancellationToken);
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(Ui.TestSaves, data.Path));
        await vm.RefreshAsync();
        await vm.PendingLoad;

        var gold = vm.Details!.Inventory.Where(r => r.FormId == "0000000F").ToList();

        Assert.NotEmpty(gold);
        Assert.All(gold, r => Assert.Equal("Septim", r.Item));
        // Not in the plugin: no name. Player-made potions (FF) are labelled from their effects instead.
        Assert.All(vm.Details.Inventory.Where(r => r.FormId != "0000000F" && !r.FormId.StartsWith("FF", StringComparison.Ordinal)), r => Assert.True(r.Unnamed));

        // The test save loads more plugins than this Data folder has: the status bar says so.
        Assert.Contains("not read", vm.NamesStatus, StringComparison.Ordinal);
        Assert.Contains("Update.esm: not in the Data folder", vm.NamesProblems, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Choosing_a_Data_folder_names_the_shown_save_again()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        Assert.False(Ui.Find<Avalonia.Controls.TextBlock>(window, "NamesStatusText").IsVisible); // the link says it instead
        Assert.True(Ui.Find<Avalonia.Controls.HyperlinkButton>(window, "ChooseDataLink").IsVisible);
        // The saves folder by name, with no second word on the Data folder; the full path is the tooltip.
        Assert.EndsWith($"in {Path.GetFileName(Ui.TestSaves.TrimEnd('/', '\\'))}", vm.Status, StringComparison.Ordinal);
        Assert.Equal(vm.SavesFolder, Avalonia.Controls.ToolTip.GetTip(Ui.Find<Avalonia.Controls.TextBlock>(window, "StatusText")));

        using var data = new TempDir();
        await File.WriteAllBytesAsync(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Septim"), TestContext.Current.CancellationToken);
        vm.ChangeDataFolder(data.Path);
        await vm.PendingLoad;

        Assert.All(vm.Details!.Inventory.Where(r => r.FormId == "0000000F"), r => Assert.Equal("Septim", r.Item));
        Assert.StartsWith("Names: game files", vm.NamesStatus, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Choosing_a_Data_folder_while_the_first_save_loads_names_it_from_that_folder()
    {
        using var data = new TempDir();
        await File.WriteAllBytesAsync(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Septim"), TestContext.Current.CancellationToken);
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(Ui.TestSaves));
        await vm.RefreshAsync(); // starts reading the first save; it is not awaited
        Assert.True(vm.IsLoading);
        Assert.Null(vm.Details);

        vm.ChangeDataFolder(data.Path);
        await vm.PendingLoad;

        Assert.All(vm.Details!.Inventory.Where(r => r.FormId == "0000000F"), r => Assert.Equal("Septim", r.Item));
        Assert.StartsWith("Names: game files", vm.NamesStatus, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_refresh_that_finds_the_game_names_the_shown_save_again()
    {
        using var data = new TempDir();
        await File.WriteAllBytesAsync(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Septim"), TestContext.Current.CancellationToken);
        var locator = new SwitchingLocator(Ui.TestSaves);
        var vm = new MainWindowViewModel(new AppSettings(), locator);
        await vm.RefreshAsync();
        await vm.PendingLoad;
        Assert.Equal("", vm.NamesStatus);
        Assert.True(vm.DataFolderMissing);

        locator.Data = data.Path; // the game was installed, then Refresh
        await vm.RefreshAsync();
        await vm.PendingLoad;

        var gold = vm.Details!.Inventory.Where(r => r.FormId == "0000000F").ToList();
        Assert.NotEmpty(gold);
        Assert.All(gold, r => Assert.Equal("Septim", r.Item));
        Assert.StartsWith("Names: game files", vm.NamesStatus, StringComparison.Ordinal);
    }

    private sealed class SwitchingLocator(string savesFolder) : IGameLocator
    {
        public string? Data { get; set; }

        public string DefaultSavesFolder => savesFolder;

        public Core.Library.DataFolderSearch FindDataFolder() => new(Data, Data is null ? null : "a test folder", 1);
    }

    [AvaloniaFact]
    public async Task A_plugin_read_without_its_strings_file_is_not_counted_as_not_read()
    {
        using var data = new TempDir();
        using var saves = new TempDir();
        File.Copy(Ui.Save7, saves.File(Path.GetFileName(Ui.Save7)));
        var save = SaveFileReader.ReadSave(Ui.Save7);
        foreach (var plugin in save.Plugins.Concat(save.LightPlugins))
        {
            await File.WriteAllBytesAsync(data.File(plugin), Plugin(0x0000000F, "MISC", "Septim"), TestContext.Current.CancellationToken);
        }

        var localised = Plugin(0x0000000F, "MISC", "Septim");
        localised[8] |= 0x80; // TES4 flags: localised, and no Strings folder in this Data folder
        await File.WriteAllBytesAsync(data.File(save.Plugins[0]), localised, TestContext.Current.CancellationToken);
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(saves.Path, data.Path));
        await vm.RefreshAsync();
        await vm.PendingLoad;

        Assert.StartsWith("Names: game files, all ", vm.NamesStatus, StringComparison.Ordinal);
        Assert.Contains("_English.STRINGS", vm.NamesProblems, StringComparison.Ordinal); // still listed in the tooltip
    }

    [Fact]
    public void Without_a_Data_folder_nothing_is_named()
    {
        var names = new GameNames(() => null);

        Assert.Null(names.For(["Skyrim.esm"], []).Name(0x0000000F));
        Assert.Null(names.Game(["Skyrim.esm"], []));
        Assert.Null(names.IngredientEffects(["Skyrim.esm"], []));
    }

    [Fact]
    public void Each_load_order_is_read_once()
    {
        using var data = new TempDir();
        File.WriteAllBytes(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Septim"));
        var names = new GameNames(() => data.Path);

        var first = names.Game(["Skyrim.esm"], []);
        Assert.Same(first, names.Game(["SKYRIM.ESM"], []));
        Assert.NotSame(first, names.Game(["Skyrim.esm", "Update.esm"], []));
        Assert.Contains(names.Game(["Skyrim.esm", "Update.esm"], [])!.Problems, p => p.StartsWith("Update.esm", StringComparison.Ordinal));
    }

    [Fact]
    public void A_plugin_is_read_once_for_every_load_order_that_holds_it()
    {
        using var data = new TempDir();
        File.WriteAllBytes(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Septim"));
        var names = new GameNames(() => data.Path);
        Assert.Equal("Septim", names.For(["Skyrim.esm"], []).Name(0x0000000F));

        // Gone from the disk, yet the next load orders (a plugin added, as between two saves) still name it:
        // Skyrim.esm was not read again.
        File.Delete(data.File("Skyrim.esm"));
        for (var i = 0; i <= GameNames.LoadOrdersKept; i++)
        {
            Assert.Equal("Septim", names.For(["Skyrim.esm", $"Mod{i}.esp"], []).Name(0x0000000F));
        }

        Assert.Equal("Septim", names.For(["Skyrim.esm"], []).Name(0x0000000F)); // no longer kept, so made again from the plugins read
        Assert.Equal(1 + GameNames.LoadOrdersKept + 1, names.Plugins(data.Path)!.Count);

        names.Clear(); // a Data folder chosen again reads the folder again
        Assert.Null(names.For(["Skyrim.esm"], []).Name(0x0000000F));
    }

    [Fact]
    public void The_load_orders_used_last_are_kept()
    {
        using var data = new TempDir();
        File.WriteAllBytes(data.File("Skyrim.esm"), Plugin(0x0000000F, "MISC", "Item A"));
        var names = new GameNames(() => data.Path);
        string[] Order(int i) => ["Skyrim.esm", $"Mod{i}.esp"];

        var first = names.Game(Order(0), []);
        var second = names.Game(Order(1), []);
        for (var i = 2; i < GameNames.LoadOrdersKept; i++)
        {
            names.Game(Order(i), []);
        }

        Assert.Same(first, names.Game(Order(0), [])); // used again: now the most recent
        names.Game(Order(GameNames.LoadOrdersKept), []); // one more than are kept: the least recent goes

        Assert.Same(first, names.Game(Order(0), []));
        Assert.NotSame(second, names.Game(Order(1), []));
    }

    [Fact]
    public void The_test_saves_load_order_starts_with_the_game()
    {

        var save = SaveFileReader.ReadSave(Ui.Save7);
        Assert.Equal("Skyrim.esm", save.Plugins[0]); // the test save's load order starts with the game
    }
}

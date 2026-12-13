using Avalonia.Headless.XUnit;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Library;

namespace EssExplorer.App.Tests;

public class SaveLoaderTests
{
    [Fact]
    public async Task A_save_is_read_with_its_load_order_and_cached_until_names_are_forgotten()
    {
        var loader = new SaveLoader(() => null, () => new FolderSaves(Ui.TestSaves));

        var loaded = await loader.LoadAsync(Ui.Save7);

        Assert.Equal("Skyrim.esm", loaded.Plugins[0]);
        Assert.Null(loaded.Game); // no Data folder: nothing names the save
        Assert.Same(loaded.Record, await loader.ReadAsync(Ui.Save7));
        loader.ForgetNames();
        Assert.NotSame(loaded.Record, await loader.ReadAsync(Ui.Save7));
    }

    [Fact]
    public void A_character_keeps_its_Timeline_until_the_saves_change()
    {
        var loader = new SaveLoader(() => null, () => new FolderSaves(Ui.TestSaves));
        var character = new CharacterViewModel(SaveCatalog.Scan(new FolderSaves(Ui.TestSaves), TestContext.Current.CancellationToken).Characters[0]);

        var timeline = loader.TimelineFor(character);
        Assert.Same(timeline, loader.TimelineFor(character));

        loader.ForgetSaves();
        var afterRefresh = loader.TimelineFor(character);
        Assert.NotSame(timeline, afterRefresh);

        loader.ForgetNames(); // Timeline values use no plugin names
        Assert.Same(afterRefresh, loader.TimelineFor(character));
    }
}

/// <summary>Where saves come from: a folder on disk, or any other <see cref="ISaveSource"/>.</summary>
public class SaveSourceTests
{
    [Fact]
    public void A_folder_lists_its_saves_only()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.File("a.ess"), [1]);
        File.WriteAllBytes(dir.File("a.skse"), [1]);
        Directory.CreateDirectory(dir.File("sub"));
        File.WriteAllBytes(Path.Combine(dir.File("sub"), "b.ess"), [1]);

        Assert.Equal([dir.File("a.ess")], new FolderSaves(dir.Path).List());
        Assert.Empty(new FolderSaves(dir.File("missing")).List());
    }

    [Fact]
    public void A_file_s_stamp_follows_its_size_and_is_null_once_it_is_gone()
    {
        using var dir = new TempDir();
        var path = dir.File("a.ess");
        var saves = new FolderSaves(dir.Path);
        File.WriteAllBytes(path, [1, 2]);

        Assert.Equal(2, saves.Stamp(path)!.Value.Length);
        File.WriteAllBytes(path, [1, 2, 3]);
        Assert.Equal(3, saves.Stamp(path)!.Value.Length);
        File.Delete(path);
        Assert.Null(saves.Stamp(path));
    }

    [AvaloniaFact]
    public async Task Saves_from_a_source_that_is_not_a_folder_are_listed_and_shown()
    {
        var bytes = await File.ReadAllBytesAsync(Ui.Save7, TestContext.Current.CancellationToken);
        var key = Path.GetFileName(Ui.Save7); // a bare name, as a browser would give a picked file
        var source = new OneSave(key, bytes);
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator("no such folder"), _ => source);

        await vm.RefreshAsync();
        await vm.PendingLoad;

        Assert.Equal(key, Assert.Single(Assert.Single(vm.Characters).Saves).Path);
        Assert.NotNull(vm.Details);
        Assert.True(source.Opened >= 2); // the header for the list, then the whole save
    }

    private sealed class OneSave(string key, byte[] bytes) : ISaveSource
    {
        public int Opened { get; private set; }

        public IReadOnlyList<string> List() => [key];

        public Stream Open(string k)
        {
            Assert.Equal(key, k);
            Opened++;
            return new MemoryStream(bytes, writable: false);
        }

        public SaveStamp? Stamp(string k) => new SaveStamp(bytes.Length, DateTime.UnixEpoch);
    }
}

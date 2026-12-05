using EssExplorer.App.ViewModels;
using EssExplorer.Core.Library;

namespace EssExplorer.App.Tests;

public class SaveLoaderTests
{
    [Fact]
    public async Task A_save_is_read_with_its_load_order_and_cached_until_names_are_forgotten()
    {
        var loader = new SaveLoader(() => null);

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
        var loader = new SaveLoader(() => null);
        var character = new CharacterViewModel(SaveCatalog.Scan(Ui.TestSaves, TestContext.Current.CancellationToken).Characters[0]);

        var timeline = loader.TimelineFor(character);
        Assert.Same(timeline, loader.TimelineFor(character));

        loader.ForgetSaves();
        var afterRefresh = loader.TimelineFor(character);
        Assert.NotSame(timeline, afterRefresh);

        loader.ForgetNames(); // Timeline values use no plugin names
        Assert.Same(afterRefresh, loader.TimelineFor(character));
    }
}

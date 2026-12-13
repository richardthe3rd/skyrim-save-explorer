using Avalonia.Headless.XUnit;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Library;

namespace EssExplorer.App.Tests;

/// <summary>The settings file when it is missing, damaged or cannot be written, and the folders when they cannot be read.</summary>
public class SettingsTests
{
    [Fact]
    public void A_missing_file_or_folder_gives_defaults_without_an_error()
    {
        using var dir = new TempDir();
        foreach (var path in new[] { dir.File("settings.json"), Path.Combine(dir.Path, "no such folder", "settings.json") })
        {
            var settings = AppSettings.Load(path);

            Assert.Null(settings.LoadError); // a first run is not a problem
            Assert.Equal(path, settings.FilePath);
            Assert.Null(settings.SavesFolder);
            Assert.Equal("System", settings.Theme);
        }
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"Theme": 5}""")]
    public void A_damaged_file_gives_defaults_and_says_why(string text)
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, text);

        var settings = AppSettings.Load(path);

        Assert.NotNull(settings.LoadError);
        Assert.Equal("System", settings.Theme);
        Assert.Equal(path, settings.FilePath); // still saved to the same place, replacing the damaged file
    }

    [Fact]
    public void A_file_that_cannot_be_opened_gives_defaults_and_says_why()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        Directory.CreateDirectory(path); // a folder where the file should be

        var settings = AppSettings.Load(path);

        Assert.NotNull(settings.LoadError);
        Assert.Null(settings.DataFolder);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"Theme": "Dark", "Map": null}""")]
    public void Missing_values_in_the_file_take_their_defaults(string text)
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, text);

        var settings = AppSettings.Load(path);

        Assert.Null(settings.LoadError);
        Assert.NotNull(settings.Map);
        Assert.Equal(100, settings.Map.Scale);
    }

    [Fact]
    public void Saving_creates_the_folder_and_in_memory_settings_save_nothing()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "SkyrimSaveExplorer", "settings.json");

        new AppSettings { FilePath = path, SavesFolder = "saves", Theme = "Light" }.Save();
        new AppSettings { SavesFolder = "elsewhere" }.Save(); // no file: nothing written, no error

        var loaded = AppSettings.Load(path);
        Assert.Equal(("saves", "Light"), (loaded.SavesFolder, loaded.Theme));
    }

    private static List<string> Logged(MainWindowViewModel vm, string area) =>
        [.. vm.Log.Snapshot().Where(e => e.Event.Area == area).Select(e => e.Event.Message)];

    [AvaloniaFact]
    public void A_settings_file_that_could_not_be_read_is_logged_at_start()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, "{ not json");

        var vm = new MainWindowViewModel(AppSettings.Load(path), new FixedLocator(dir.Path));

        Assert.Contains(Logged(vm, "settings"), m => m.StartsWith($"{path} could not be read, defaults used:", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void Settings_that_cannot_be_written_are_reported_and_logged_not_thrown()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("blocker"), ""); // a file where the settings folder should be
        var settings = new AppSettings { FilePath = Path.Combine(dir.Path, "blocker", "settings.json") };
        var vm = new MainWindowViewModel(settings, new FixedLocator(dir.Path));

        vm.SetTheme("Dark");

        Assert.Equal("Dark", vm.Theme); // the choice still applies for this run
        Assert.StartsWith($"Could not save settings to {settings.FilePath}:", vm.Status, StringComparison.Ordinal);
        Assert.Equal([vm.Status], Logged(vm, "settings"));
    }

    /// <summary>A locator whose Data folder search fails as a lost network drive would.</summary>
    private sealed class FailingLocator(string savesFolder) : IGameLocator
    {
        public string DefaultSavesFolder => savesFolder;

        public DataFolderSearch FindDataFolder() => throw new IOException("The network path was not found.");
    }

    [AvaloniaFact]
    public async Task A_failure_reading_the_folders_clears_the_saves_and_is_logged()
    {
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(Ui.TestSaves));
        await vm.RefreshAsync();
        Assert.NotEmpty(vm.Characters);

        var failing = new MainWindowViewModel(new AppSettings(), new FailingLocator(Ui.TestSaves));
        await failing.RefreshAsync();

        Assert.Empty(failing.Characters);
        Assert.Null(failing.SelectedCharacter);
        Assert.Null(failing.Details);
        Assert.Equal($"Could not read {Ui.TestSaves}: The network path was not found.", failing.Status);
        Assert.Equal([failing.Status], Logged(failing, "saves folder"));
    }
}

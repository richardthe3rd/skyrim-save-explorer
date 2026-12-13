using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EssExplorer.App.Services;
using EssExplorer.Core.GameData;
using EssExplorer.Core.Library;

namespace EssExplorer.App.ViewModels;

/// <summary>
/// The main screen: characters found in the saves folder (picked from a button), the saves of the
/// chosen character (a strip, oldest first), and the details of the chosen save (decoded in the background).
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly AppSettings settings;
    private readonly IGameLocator locator;
    private readonly SaveLoader loader;
    private readonly Func<string, ISaveSource> savesIn;
    private ISaveSource saves; // the saves folder's, as of the last refresh
    private int loadVersion;
    private int refreshVersion;
    private string? dataFolderFoundBy;
    private int dataFolderTried;
    private ShownSave? shownSave;
    private string? loadingPath; // the save shown, or being read to be shown; null when none
    private string? preferredSave; // during a refresh: the save to pick for the character again

    // Logged once each, so repeated refreshes do not fill the diagnostic log with the same lines.
    private readonly HashSet<(string Path, string Error)> loggedUnreadable = [];
    private bool loggedNoDataFolder;

    /// <param name="settings">The saved settings; changes are written back to them.</param>
    /// <param name="locator">Finds the default saves folder and the game's Data folder.</param>
    /// <param name="savesIn">The source of saves for a saves folder; by default the folder on disk.</param>
    public MainWindowViewModel(AppSettings settings, IGameLocator locator, Func<string, ISaveSource>? savesIn = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(locator);
        this.settings = settings;
        this.locator = locator;
        this.savesIn = savesIn ?? (folder => new FolderSaves(folder));
        SavesFolder = settings.SavesFolder ?? locator.DefaultSavesFolder;
        saves = this.savesIn(SavesFolder);
        loader = new SaveLoader(() => DataFolder, () => saves);
        Theme = Themes.Contains(settings.Theme) ? settings.Theme : "System";
        MapImage = new MapImageViewModel(settings.Map, SaveSettings);
        if (settings.LoadError is { } error)
        {
            Log.Add("settings", $"{settings.FilePath} could not be read, defaults used: {error}");
        }
    }

    /// <summary>Problems met since the app started, for the diagnostics report.</summary>
    public DiagnosticLog Log { get; } = new();

    /// <summary>The picture under the Map tab, shared by every save.</summary>
    public MapImageViewModel MapImage { get; }

    public static IReadOnlyList<string> Themes { get; } = ["System", "Light", "Dark"];

    public ObservableCollection<CharacterViewModel> Characters { get; } = [];

    public ObservableCollection<UnreadableSave> Unreadable { get; } = [];

    [ObservableProperty]
    public partial string SavesFolder { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DataFolderMissing))]
    public partial string? DataFolder { get; set; }

    /// <summary>The game's Data folder was not found; the status bar offers to choose it.</summary>
    public bool DataFolderMissing => DataFolder is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CharacterButtonText))]
    public partial CharacterViewModel? SelectedCharacter { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OlderSaveCommand), nameof(NewerSaveCommand))]
    public partial SaveViewModel? SelectedSave { get; set; }

    /// <summary>The character button's label: the chosen character, or what to do when there is none.</summary>
    /// <summary>The character's name; for a save opened on its own, the name in that save.</summary>
    public string CharacterButtonText => SelectedCharacter?.Name
        ?? Details?.Name
        ?? (Characters.Count == 0 ? "No characters" : "Choose a character");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(WindowTitle), nameof(CharacterButtonText), nameof(HasDetails))]
    public partial SaveDetailsViewModel? Details { get; set; }

    public bool HasDetails => Details is not null;

    /// <summary>Names the character and save shown, so the taskbar and screen readers say which.</summary>
    public string WindowTitle => Details is null
        ? "Skyrim save explorer"
        : $"{Details.Name} · {SelectedSave?.Title ?? System.IO.Path.GetFileNameWithoutExtension(Details.Path)} · Skyrim save explorer";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial string? DetailsError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>One of <see cref="Themes"/>; the window applies it to the application.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemTheme), nameof(IsLightTheme), nameof(IsDarkTheme))]
    public partial string Theme { get; set; }

    public bool IsSystemTheme => Theme == "System";

    public bool IsLightTheme => Theme == "Light";

    public bool IsDarkTheme => Theme == "Dark";

    [RelayCommand]
    public void SetTheme(string theme)
    {
        if (Themes.Contains(theme))
        {
            Theme = theme;
        }
    }

    partial void OnThemeChanged(string value)
    {
        if (settings.Theme != value)
        {
            settings.Theme = value;
            SaveSettings();
        }
    }

    /// <summary>Step to the character's save made before the one shown.</summary>
    [RelayCommand(CanExecute = nameof(CanStepOlder))]
    public void OlderSave() => Step(+1);

    /// <summary>Step to the character's save made after the one shown.</summary>
    [RelayCommand(CanExecute = nameof(CanStepNewer))]
    public void NewerSave() => Step(-1);

    private bool CanStepOlder() => IndexOfSelected() is var i && i >= 0 && i + 1 < SelectedCharacter!.Saves.Count;

    private bool CanStepNewer() => IndexOfSelected() > 0;

    /// <summary>Position of the shown save in the character's saves (newest first), or -1.</summary>
    private int IndexOfSelected() => SelectedCharacter is { } c && SelectedSave is { } s ? IndexOf(c.Saves, s) : -1;

    private static int IndexOf(IReadOnlyList<SaveViewModel> saves, SaveViewModel save)
    {
        for (var i = 0; i < saves.Count; i++)
        {
            if (ReferenceEquals(saves[i], save))
            {
                return i;
            }
        }

        return -1;
    }

    private void Step(int by)
    {
        var i = IndexOfSelected();
        if (i >= 0 && i + by >= 0 && i + by < SelectedCharacter!.Saves.Count)
        {
            SelectedSave = SelectedCharacter.Saves[i + by];
        }
    }

    public bool ShowPlaceholder => Details is null && DetailsError is null && !IsLoading;

    public string Placeholder => Characters.Count == 0
        ? $"No saves found in {SavesFolder}. Choose the saves folder from the File menu, or open a save file."
        : "Pick a save to see its details.";

    /// <summary>The background decode started by the last selection; tests await it.</summary>
    public Task PendingLoad { get; private set; } = Task.CompletedTask;

    /// <summary>Re-read the saves folder (headers only) and the game folder.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        var folder = SavesFolder;
        var source = this.saves = savesIn(folder);
        var version = ++refreshVersion;
        var previous = SelectedCharacter?.Key;
        var previousSave = SelectedSave?.Path;
        Status = $"Reading {folder}…";
        SaveCatalog catalog;
        string? data;
        DataFolderSearch search;
        string? searchError;
        try
        {
            (catalog, (search, searchError)) = await Task.Run(() => (SaveCatalog.Scan(source), FindDataFolder()));
            data = search.Folder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            if (version == refreshVersion)
            {
                Characters.Clear();
                Unreadable.Clear();
                SelectedCharacter = null;
                ClearDetails();
                Status = $"Could not read {folder}: {e.Message}";
                Log.Add("saves folder", Status);
                OnPropertyChanged(nameof(Placeholder));
                OnPropertyChanged(nameof(CharacterButtonText));
            }

            return;
        }

        if (version != refreshVersion)
        {
            return; // a newer refresh started while this one was scanning; it will report
        }

        if (!string.Equals(data, DataFolder, StringComparison.Ordinal))
        {
            loader.ForgetNames(); // the game was found, moved or removed since the last refresh
        }

        DataFolder = data;
        (dataFolderFoundBy, dataFolderTried) = (search.FoundBy, search.Tried);
        loader.ForgetSaves(); // the folder may have new saves
        Characters.Clear();
        foreach (var c in catalog.Characters)
        {
            Characters.Add(new CharacterViewModel(c));
        }

        Unreadable.Clear();
        foreach (var u in catalog.Unreadable)
        {
            Unreadable.Add(u);
            if (loggedUnreadable.Add((u.Path, u.Error)))
            {
                Log.Add("saves folder", $"{DiagnosticsReport.SaveFileLabel(u.Path)} is not a readable save: {DiagnosticsReport.Scrub(u.Error, u.Path)}");
            }
        }

        if (searchError is not null)
        {
            Log.Add("game data", $"the search for the Data folder failed, so names are not shown: {searchError}");
        }
        else if (data is null && !loggedNoDataFolder)
        {
            Log.Add("game data", $"no Data folder holding {GameFolders.MasterFile} found ({dataFolderTried} game folder(s) tried)");
        }

        loggedNoDataFolder = data is null;

        var saves = catalog.Characters.Sum(c => c.Saves.Count);
        // The folder's name only; its full path is the status text's tooltip. Whether the Data folder was found is said
        // once, beside it (the names status, or the link to choose one), not here as well.
        Status = $"{Characters.Count} character{(Characters.Count == 1 ? "" : "s")}, {saves} save{(saves == 1 ? "" : "s")} in {FolderName(folder)}"
            + (catalog.Unreadable.Count > 0 ? $" ({catalog.Unreadable.Count} unreadable)" : "");
        OnPropertyChanged(nameof(Placeholder));
        OnPropertyChanged(nameof(CharacterButtonText));
        preferredSave = previousSave; // keep the save shown, if the folder still holds it
        try
        {
            SelectedCharacter = Characters.FirstOrDefault(c => c.Key == previous) ?? Characters.FirstOrDefault();
        }
        finally
        {
            preferredSave = null;
        }

        if (SelectedCharacter is null)
        {
            ClearDetails(); // nothing to show: also drop a file opened from elsewhere or an old error
        }
    }

    /// <summary>
    /// The Data folder: the one chosen in the settings, else the locator's search. A search that fails (a drive or
    /// share that cannot be read) counts as not found, with the reason, so the saves are still shown.
    /// </summary>
    private (DataFolderSearch Search, string? Error) FindDataFolder()
    {
        if (settings.DataFolder is { } chosen)
        {
            return (new DataFolderSearch(chosen, "chosen in settings", 0), null);
        }

        try
        {
            return (locator.FindDataFolder(), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return (new DataFolderSearch(null, null, 0), e.Message);
        }
    }

    /// <summary>Use another saves folder and remember it.</summary>
    public Task ChangeSavesFolderAsync(string folder)
    {
        SavesFolder = folder;
        settings.SavesFolder = folder;
        SaveSettings();
        return RefreshAsync();
    }

    /// <summary>Use another game Data folder and remember it.</summary>
    public void ChangeDataFolder(string folder)
    {
        settings.DataFolder = folder;
        SaveSettings();
        DataFolder = folder;
        (dataFolderFoundBy, dataFolderTried) = ("chosen in settings", 0);
        loader.ForgetNames();
        if (loadingPath is { } shown)
        {
            // Show the save again with the new folder's names; a load still in flight is overtaken.
            PendingLoad = LoadAsync(shown);
        }
    }

    /// <summary>Show a save that is not in the saves folder (File → Open save file).</summary>
    public Task OpenFileAsync(string path)
    {
        SelectedCharacter = null;
        SelectedSave = null;
        return PendingLoad = LoadAsync(path);
    }

    private void SaveSettings()
    {
        try
        {
            settings.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Could not save settings to {settings.FilePath}: {e.Message}";
            Log.Add("settings", Status);
        }
    }

    /// <summary>
    /// Picking a character picks its newest save (during a refresh, the save shown before it). This runs after SelectedCharacter's change is
    /// announced, so the strip bound to SelectedCharacter.History already holds the save being selected.
    /// </summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SelectedCharacter))
        {
            SelectedSave = SelectedCharacter is { Saves.Count: > 0 } c
                ? c.Saves.FirstOrDefault(s => s.Path == preferredSave) ?? c.Saves[0]
                : null;
        }
    }

    partial void OnSelectedSaveChanged(SaveViewModel? value)
    {
        if (value is not null)
        {
            PendingLoad = LoadAsync(value.Path);
        }
        else if (SelectedCharacter is null)
        {
            // No character (the folder changed or is empty): drop the shown save and any load in flight.
            // A save list that briefly clears its selection while switching characters does not count.
            ClearDetails();
        }
    }

    private void ClearDetails()
    {
        loadVersion++;
        loadingPath = null;
        IsLoading = false;
        Details = null;
        DetailsError = null;
        NamesStatus = "";
        NamesProblems = null;
        shownSave = null;
        RefreshDiagnostics();
    }

    /// <summary>Where the shown save's names came from, and the plugins that could not be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNamesStatus))]
    public partial string NamesStatus { get; private set; } = "";

    [ObservableProperty]
    public partial string? NamesProblems { get; private set; }

    public bool HasNamesStatus => NamesStatus.Length > 0;

    /// <summary>The last part of a folder's path ("Saves"), or the path itself for a root.</summary>
    internal static string FolderName(string folder) =>
        System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } name ? name : folder;

    /// <summary>What the status bar's link to choose the Data folder leaves out, as its tooltip.</summary>
    public static string DataFolderHelp =>
        "No game Data folder was found. Without it there are no item, quest or place names, no item weights or values, " +
        "and most map markers have no position.";

    // Without a Data folder the status bar's link says so; the names status is then empty, so it is not said twice.
    private static (string Status, string? Problems) DescribeNames(LoadedSave save)
    {
        if (save.Game is not { } game)
        {
            return ("", null);
        }

        var total = save.Plugins.Count + save.LightPlugins.Count;
        var problems = game.Problems.Count == 0 ? null : string.Join(Environment.NewLine, game.Problems);
        // Problems also holds notes on plugins that were read (a missing strings file), so count the plugins.
        var notRead = game.Plugins.Count(p => p.Result is PluginReadResult.Missing or PluginReadResult.Failed);
        return notRead switch
        {
            0 => ($"Names: game files, all {total} plugins", problems),
            _ when game.Count == 0 => ($"Names: none; none of the {total} plugins could be read", problems),
            _ => ($"Names: game files, {notRead} of {total} plugins not read", problems),
        };
    }

    /// <summary>The diagnostics panel above the status bar is open.</summary>
    [ObservableProperty]
    public partial bool IsDiagnosticsOpen { get; set; }

    /// <summary>The report the diagnostics panel shows and copies; made when the panel opens and after each save is shown.</summary>
    [ObservableProperty]
    public partial string DiagnosticsText { get; private set; } = "";

    [RelayCommand]
    public void ToggleDiagnostics() => IsDiagnosticsOpen = !IsDiagnosticsOpen;

    partial void OnIsDiagnosticsOpenChanged(bool value) => RefreshDiagnostics();

    /// <summary>Remake the report if the panel is open (it is not kept up to date while closed).</summary>
    [RelayCommand]
    public void RefreshDiagnostics()
    {
        if (IsDiagnosticsOpen)
        {
            DiagnosticsText = MakeDiagnosticsReport();
        }
    }

    /// <summary>The diagnostics report for the app's state now.</summary>
    public string MakeDiagnosticsReport() => DiagnosticsReport.Build(new DiagnosticsInput
    {
        SettingsFile = settings.FilePath,
        SettingsError = settings.LoadError,
        SavesFolder = SavesFolder,
        SavesFolderChosen = settings.SavesFolder is not null,
        DataFolder = DataFolder,
        DataFolderFoundBy = dataFolderFoundBy,
        DataFolderTried = dataFolderTried,
        Language = loader.Language,
        Characters = Characters.Count,
        Saves = Characters.Sum(c => c.Saves.Count),
        Shown = shownSave,
        TimelineFailures = [.. (Details?.Timeline.FailedSaves ?? []).Select(f => $"{ReportTitle(f.Path)}: {DiagnosticsReport.Scrub(f.Message, f.Path)}")],
        Events = Log.Snapshot(),
        EventsDropped = Log.Dropped,
        Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    });

    private async Task LoadAsync(string path)
    {
        var version = ++loadVersion;
        loadingPath = path;
        Core.Explorer.ExplorerRecord? shown = null;
        IsLoading = true;
        DetailsError = null;
        Details = null;
        shownSave = null; // the report must not describe the previous save while this one loads or if it fails
        RefreshDiagnostics();
        var title = ReportTitle(path);
        try
        {
            var loaded = await loader.LoadAsync(path);
            var record = loaded.Record;
            if (version == loadVersion)
            {
                shown = record;
                var timeline = loader.TimelineFor(SelectedCharacter);
                loader.PauseTimelinesExcept(timeline); // another character's Timeline no longer needs reading
                Details = new SaveDetailsViewModel(record, path, loaded.Names, loaded.Objectives, loaded.Game) { Timeline = timeline, Map = new MapViewModel(record, timeline, MapImage, loaded.Markers) };
                (NamesStatus, NamesProblems) = DescribeNames(loaded);
                shownSave = new ShownSave(title, record, loaded.Plugins, loaded.LightPlugins, loaded.Game);
                if (record.PlayerStateError is { } stateError)
                {
                    Log.Add("decode", $"{title}: player state (inferred layout) not read: {stateError}");
                }

                RefreshDiagnostics();
            }
        }
#pragma warning disable CA1031 // any failure in a save (including the inferred layouts) is shown, not fatal
        catch (Exception e)
#pragma warning restore CA1031
        {
            if (version == loadVersion)
            {
                DetailsError = $"{System.IO.Path.GetFileName(path)} could not be read: {e.Message}";
                Log.Add("decode", $"{title} could not be read: {e.GetType().Name}: {DiagnosticsReport.Scrub(e.Message, path)}");
                RefreshDiagnostics();
            }
        }
        finally
        {
            if (version == loadVersion)
            {
                IsLoading = false;
            }
        }

        if (version == loadVersion && Details is { } details && shown is not null)
        {
            await LoadChangesAsync(details, shown, path, version);
        }
    }

    /// <summary>Read the save this character made before <paramref name="path"/> and compare it with <paramref name="current"/>, the record shown.</summary>
    private async Task LoadChangesAsync(SaveDetailsViewModel details, Core.Explorer.ExplorerRecord current, string path, int version)
    {
        var saves = SelectedCharacter?.Saves;
        var index = saves?.ToList().FindIndex(s => s.Path == path) ?? -1;
        if (saves is null || index < 0)
        {
            details.Changes = ChangesViewModel.NoPrevious("This save was opened on its own, so there is no earlier save of the character to compare it with.");
            return;
        }

        if (index + 1 >= saves.Count)
        {
            details.Changes = ChangesViewModel.NoPrevious();
            return;
        }

        var previous = saves[index + 1];
        details.Changes = ChangesViewModel.Reading(previous.Title);
        try
        {
            var before = await loader.ReadAsync(previous.Path);
            if (version == loadVersion)
            {
                details.Changes = ChangesViewModel.Compare(current, before, previous.Title);
            }
        }
#pragma warning disable CA1031 // as above: an unreadable earlier save is reported in the tab
        catch (Exception e)
#pragma warning restore CA1031
        {
            if (version == loadVersion)
            {
                details.Changes = ChangesViewModel.Failed(previous.Title, e.Message);
                Log.Add("decode", $"{previous.ReportTitle} (for the Changes tab) could not be read: {e.GetType().Name}: {DiagnosticsReport.Scrub(e.Message, previous.Path)}");
            }
        }
    }

    /// <summary>A save's title for the diagnostics report, which leaves out file names (see <see cref="SaveViewModel.ReportTitle"/>).</summary>
    private string ReportTitle(string path) =>
        Characters.SelectMany(c => c.Saves).FirstOrDefault(s => s.Path == path)?.ReportTitle ?? "A save opened on its own";
}

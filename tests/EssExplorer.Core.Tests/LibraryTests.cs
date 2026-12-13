using EssExplorer.Core.Decoding;
using EssExplorer.Core.Library;
using static EssExplorer.Core.Tests.EssBuild;

namespace EssExplorer.Core.Tests;

/// <summary>Finding saves and the game install: file names, grouping, Steam library files.</summary>
public class LibraryTests
{
    [Theory]
    [InlineData("Save7_9CA29144_1_416C64726963_Tamriel_001814_20261127100835_13_1.ess", "Save", 7, "9CA29144")]
    [InlineData("Quicksave0_9ca29144_1_41_MarkarthUnderStoneKeep_001920_20261130100746_14_1.ess", "Quicksave", 0, "9CA29144")]
    [InlineData("Autosave3_E51D9E8E_0_4E76696469616E_Tamriel_000552_20261030141425_9_1.ess", "Autosave", 3, "E51D9E8E")]
    [InlineData("EditorSave_A7994105_0_50_Tamriel_000004_20261101160626_1_1.ess", "EditorSave", null, "A7994105")]
    [InlineData("Save99999999999_9CA29144_0_41.ess", "Save", null, "9CA29144")] // number too big for int: still grouped
    public void Save_file_names_give_the_character_id(string file, string kind, int? number, string id)
    {
        Assert.Equal(new SaveFileName(kind, number, id), SaveFileName.TryParse(Path.Combine("Saves", file)));
    }

    [Theory]
    [InlineData("aldric.ess")]
    [InlineData("Save7_9CA2914_1_x.ess")] // 7 hex digits
    [InlineData("Save7_9CA2914G_1_x.ess")]
    public void Other_file_names_have_no_character_id(string file)
    {
        Assert.Null(SaveFileName.TryParse(file));
    }

    private static SaveSummary Summary(string file, ulong filetime, string? player = null)
    {
        var s = SaveSummaryReader.Read(new MemoryStream(Build(filetime: filetime)), file);
        return player is null ? s : s with { Header = s.Header with { PlayerName = player } };
    }

    [Fact]
    public void Saves_group_by_character_id_newest_first_and_characters_by_last_played()
    {
        const ulong Day = 864_000_000_000;
        const ulong T = 133_000_000_000_000_000;
        var characters = SaveCatalog.Group(
        [
            Summary("Save1_AAAAAAAA_0_x.ess", T, "Prisoner"),
            Summary("Save2_AAAAAAAA_0_x.ess", T + (3 * Day), "Aldric"), // renamed in game: still one character
            Summary("Save1_BBBBBBBB_0_x.ess", T + Day, "Elise"),
            Summary("renamed.ess", T + (2 * Day), "Elise"), // no ID in the name: grouped by player name
        ]);

        Assert.Equal(["AAAAAAAA", "name:Elise", "BBBBBBBB"], characters.Select(c => c.Key));
        Assert.Equal("Aldric", characters[0].Name); // the newest save's name
        Assert.Equal(["Save2_AAAAAAAA_0_x.ess", "Save1_AAAAAAAA_0_x.ess"], characters[0].Saves.Select(s => s.Path));
    }

    [Fact]
    public void Scan_reads_headers_and_lists_unreadable_files()
    {
        var source = new MemorySaves { ["Save1_AAAAAAAA_0_x.ess"] = Build(), ["broken.ess"] = [1, 2, 3] };

        var catalog = SaveCatalog.Scan(source, TestContext.Current.CancellationToken);

        Assert.Equal("Aldric", Assert.Single(catalog.Characters).Name);
        Assert.Equal("broken.ess", Assert.Single(catalog.Unreadable).Path);
    }

    [Fact]
    public void Scan_of_many_files_is_ordered_whatever_order_the_reads_finish_in()
    {
        var source = new MemorySaves();
        var save = Build();
        for (var i = 0; i < 40; i++)
        {
            source[$"Save{i}_{i % 3:X8}_0_x.ess"] = save;
            source[$"broken{i:D2}.ess"] = [1, 2, 3];
        }

        var cancel = TestContext.Current.CancellationToken;
        var first = SaveCatalog.Scan(source, cancel);
        var second = SaveCatalog.Scan(source, cancel);

        Assert.Equal(3, first.Characters.Count);
        Assert.Equal(40, first.Characters.Sum(c => c.Saves.Count));
        Assert.Equal(40, first.Unreadable.Count);
        Assert.Equal(first.Unreadable.Select(u => u.Path).Order(StringComparer.Ordinal), first.Unreadable.Select(u => u.Path));
        Assert.Equal(
            first.Characters.SelectMany(c => c.Saves).Select(s => s.Path),
            second.Characters.SelectMany(c => c.Saves).Select(s => s.Path));
    }

    [Fact]
    public void A_save_that_cannot_be_opened_is_listed_as_unreadable()
    {
        var source = new MemorySaves { ["Save1_AAAAAAAA_0_x.ess"] = Build() };
        source.Unopenable.Add("Save2_AAAAAAAA_0_x.ess");

        var catalog = SaveCatalog.Scan(source, TestContext.Current.CancellationToken);

        Assert.Single(catalog.Characters);
        var unreadable = Assert.Single(catalog.Unreadable);
        Assert.Equal(("Save2_AAAAAAAA_0_x.ess", "locked"), (unreadable.Path, unreadable.Error));
    }

    [Fact]
    public void A_failure_to_list_reaches_the_caller_as_itself()
    {
        var source = new MemorySaves { ListFails = true };

        Assert.Throws<IOException>(() => SaveCatalog.Scan(source, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Thumbnail_is_the_rounded_mean_of_each_block()
    {
        // 4x2 pixels, at most 2 wide: factor 2, so two pixels, each the mean of a 2x2 block.
        byte[] rgba =
        [
            0, 10, 100, 255,   2, 10, 100, 255,   50, 0, 0, 255,   51, 0, 0, 255,
            0, 11, 100, 255,   2, 10, 101, 255,   50, 0, 0, 255,   50, 0, 0, 255,
        ];
        var t = Thumbnail.FromScreenshot(rgba, 4, 2, maxWidth: 2);
        Assert.Equal((2, 1), (t.Width, t.Height));
        Assert.Equal(new byte[] { 1, 10, 100, 255, 50, 0, 0, 255 }, t.Rgba); // 1.0, 10.25, 100.25; 50.25
    }

    [Fact]
    public void Thumbnail_rows_and_columns_come_from_their_own_blocks()
    {
        // 4x4 pixels at most 2 wide: four 2x2 blocks, each of one grey level, in reading order.
        var rgba = new byte[4 * 4 * 4];
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var level = (byte)(10 * (1 + (2 * (y / 2)) + (x / 2)));
                rgba.AsSpan(((y * 4) + x) * 4, 4).Fill(level);
            }
        }

        var t = Thumbnail.FromScreenshot(rgba, 4, 4, maxWidth: 2);
        Assert.Equal((2, 2), (t.Width, t.Height));
        Assert.Equal(new byte[] { 10, 10, 10, 10, 20, 20, 20, 20, 30, 30, 30, 30, 40, 40, 40, 40 }, t.Rgba);
    }

    [Theory]
    [InlineData(320u, 192u, 160, 160, 96)] // the size in the saves seen
    [InlineData(160u, 96u, 160, 160, 96)] // small enough already
    [InlineData(330u, 200u, 160, 110, 66)] // factor 3; the column and two rows left over are dropped
    [InlineData(1000u, 2u, 1, 500, 1)] // the factor is capped at the height, so there is always a row
    public void Thumbnail_size(uint width, uint height, int maxWidth, int expectedWidth, int expectedHeight)
    {
        var t = Thumbnail.FromScreenshot(new byte[width * height * 4], width, height, maxWidth);
        Assert.Equal((expectedWidth, expectedHeight), (t.Width, t.Height));
        Assert.Equal(expectedWidth * expectedHeight * 4, t.Rgba.Length);
    }

    [Fact]
    public void Screenshot_of_the_wrong_length_has_no_thumbnail()
    {
        Assert.Same(Thumbnail.Empty, Thumbnail.FromScreenshot(new byte[10], 4, 2));
        Assert.Same(Thumbnail.Empty, Thumbnail.FromScreenshot([], 0, 0));
        Assert.Same(Thumbnail.Empty, Thumbnail.FromScreenshot([], 0, 5)); // no columns
        Assert.Same(Thumbnail.Empty, Thumbnail.FromScreenshot([], 5, 0)); // no rows
        Assert.Same(Thumbnail.Empty, Thumbnail.FromScreenshot(new byte[4 * ((1 << 16) + 1)], 1, (1 << 16) + 1)); // over 65536 rows
    }

    [Fact]
    public void A_screenshot_65536_pixels_tall_is_the_largest_kept()
    {
        var t = Thumbnail.FromScreenshot(new byte[(1 << 16) * 4], 1, 1 << 16);

        Assert.Equal((1, 1 << 16), (t.Width, t.Height));
        Assert.Throws<ArgumentOutOfRangeException>(() => Thumbnail.FromScreenshot(new byte[4], 1, 1, maxWidth: 0));
    }

    [Fact]
    public void Screenshot_size_that_overflows_is_a_decode_error()
    {
        // Width and height 0x80000000: 4 * w * h wraps to 0 in 64 bits.
        var blob = Build();
        var header = Header();
        var shotOffset = 13 + 4 + header.Length - 2 - 8; // ShotWidth, ShotHeight, then u16 compression
        BitConverter.GetBytes(0x80000000u).CopyTo(blob, shotOffset);
        BitConverter.GetBytes(0x80000000u).CopyTo(blob, shotOffset + 4);

        Assert.Throws<DecodeException>(() => SaveSummaryReader.Read(new MemoryStream(blob)));
        Assert.Throws<DecodeException>(() => SaveFileReader.DecodeFile(blob));
    }

    [Fact]
    public void Scan_of_a_source_with_no_saves_is_empty()
    {
        Assert.Same(SaveCatalog.Empty, SaveCatalog.Scan(new MemorySaves(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Saves_folder_is_under_documents()
    {
        Assert.Equal(
            Path.Combine("D", "My Games", "Skyrim Special Edition", "Saves"),
            GameFolders.SavesFolder("D"));
    }

    // Shape of a real steamapps/libraryfolders.vdf (Steam client 2024+).
    private const string Vdf = """
        "libraryfolders"
        {
        	"0"
        	{
        		"path"		"C:\\Program Files (x86)\\Steam"
        		"label"		""
        		"apps"
        		{
        			"228980"		"405636098"
        		}
        	}
        	"1"
        	{
        		"path"		"D:\\SteamLibrary"
        		"apps"
        		{
        			"489830"		"15829471232"
        			"72850"		"5948104"
        		}
        	}
        }
        """;

    [Fact]
    public void Library_listing_the_game_comes_first()
    {
        Assert.Equal([@"D:\SteamLibrary", @"C:\Program Files (x86)\Steam"], GameFolders.LibraryFolders(Vdf));
    }

    private sealed class FakeDisk : IFolderProbe
    {
        public Dictionary<string, string> Files { get; } = [];

        public List<string> Folders { get; } = [];

        public string? ReadText(string path) => Files.GetValueOrDefault(path);

        public bool FileExists(string path) => Files.ContainsKey(path);

        public IEnumerable<string> Subfolders(string path) =>
            Folders.Where(f => Path.GetDirectoryName(f) == path);

        public void Game(params string[] parts) => Files[Path.Combine([.. parts, "Data", "Skyrim.esm"])] = "";
    }

    private static readonly string SteamRoot = Path.Combine("C", "Steam");

    private static string Data(params string[] parts) => Path.Combine([.. parts, "Data"]);

    [Fact]
    public void Data_folder_is_found_in_a_library_or_the_steam_folder()
    {
        var disk = new FakeDisk();
        disk.Files[Path.Combine(SteamRoot, "steamapps", "libraryfolders.vdf")] = Vdf;
        var search = new GameSearch([], [SteamRoot], []);
        Assert.Null(GameFolders.FindDataFolder(search, disk));

        disk.Game(SteamRoot, "steamapps", "common", "Skyrim Special Edition");
        Assert.Equal(Data(SteamRoot, "steamapps", "common", "Skyrim Special Edition"), GameFolders.FindDataFolder(search, disk));

        disk.Game(@"D:\SteamLibrary", "steamapps", "common", "Skyrim Special Edition"); // the library listing the game comes first
        Assert.Equal(Data(@"D:\SteamLibrary", "steamapps", "common", "Skyrim Special Edition"), GameFolders.FindDataFolder(search, disk));
    }

    [Fact]
    public void A_recorded_game_folder_counts_only_when_it_holds_Skyrim_esm()
    {
        var disk = new FakeDisk();
        var moved = Path.Combine("E", "Old Skyrim");
        var real = Path.Combine("E", "Skyrim");
        disk.Game(SteamRoot, "steamapps", "common", "Skyrim Special Edition");
        var search = new GameSearch([moved, real], [SteamRoot], []);

        Assert.Equal(Data(SteamRoot, "steamapps", "common", "Skyrim Special Edition"), GameFolders.FindDataFolder(search, disk));
        disk.Game(real);
        Assert.Equal(Data(real), GameFolders.FindDataFolder(search, disk));
    }

    [Fact]
    public void Proton_saves_are_found_in_the_library_holding_the_game_prefix()
    {
        var disk = new FakeDisk();
        disk.Files[Path.Combine(SteamRoot, "steamapps", "libraryfolders.vdf")] = Vdf;
        Assert.Null(GameFolders.ProtonSavesFolder([SteamRoot], disk));

        static string Saves(string library, string documents) => Path.Combine(
            library, "steamapps", "compatdata", "489830", "pfx", "drive_c", "users", "steamuser", documents,
            "My Games", "Skyrim Special Edition", "Saves");

        disk.Folders.Add(Saves(SteamRoot, "My Documents"));
        Assert.Equal(Saves(SteamRoot, "My Documents"), GameFolders.ProtonSavesFolder([SteamRoot], disk));

        disk.Folders.Add(Saves(@"D:\SteamLibrary", "Documents")); // libraries come before the Steam folder itself
        Assert.Equal(Saves(@"D:\SteamLibrary", "Documents"), GameFolders.ProtonSavesFolder([SteamRoot], disk));
    }

    [Fact]
    public void The_app_manifest_names_the_install_folder()
    {
        var disk = new FakeDisk();
        disk.Files[Path.Combine(SteamRoot, "steamapps", "appmanifest_489830.acf")] =
            "\"AppState\"\n{\n\t\"appid\"\t\t\"489830\"\n\t\"installdir\"\t\t\"Skyrim AE\"\n}";
        disk.Game(SteamRoot, "steamapps", "common", "Skyrim AE");

        Assert.Equal(Data(SteamRoot, "steamapps", "common", "Skyrim AE"), GameFolders.FindDataFolder(new GameSearch([], [SteamRoot], []), disk));
    }

    [Fact]
    public void Usual_folders_under_each_drive_are_tried()
    {
        var disk = new FakeDisk();
        var c = Path.Combine("root", "C");
        var d = Path.Combine("root", "D");
        var search = new GameSearch([], [], [c, d]);

        disk.Game(d, "SteamLibrary", "steamapps", "common", "Skyrim Special Edition");
        Assert.Equal(Data(d, "SteamLibrary", "steamapps", "common", "Skyrim Special Edition"), GameFolders.FindDataFolder(search, disk));

        var xbox = Path.Combine(c, "XboxGames", "The Elder Scrolls V- Skyrim Special Edition (PC)");
        disk.Folders.Add(xbox);
        disk.Game(xbox, "Content");
        disk.Files.Remove(Path.Combine(Data(d, "SteamLibrary", "steamapps", "common", "Skyrim Special Edition"), "Skyrim.esm"));
        Assert.Equal(Data(xbox, "Content"), GameFolders.FindDataFolder(search, disk));

        disk.Game(c, "GOG Games", "Skyrim Anniversary Edition");
        Assert.Equal(Data(c, "GOG Games", "Skyrim Anniversary Edition"), GameFolders.FindDataFolder(search, disk));
    }

    [Fact]
    public void The_search_says_where_the_Data_folder_was_found()
    {
        var disk = new FakeDisk();
        var recorded = Path.Combine("E", "Skyrim");
        var search = new GameSearch([recorded], [SteamRoot], []);

        var none = GameFolders.Search(search, disk);
        Assert.Equal((null, null), (none.Folder, none.FoundBy));
        Assert.Equal(2, none.Tried);

        disk.Game(SteamRoot, "steamapps", "common", "Skyrim Special Edition");
        Assert.Equal(new DataFolderSearch(Data(SteamRoot, "steamapps", "common", "Skyrim Special Edition"), "the Steam folder", 2), GameFolders.Search(search, disk));

        disk.Game(recorded);
        Assert.Equal(new DataFolderSearch(Data(recorded), "a game folder the platform recorded (registry)", 1), GameFolders.Search(search, disk));
    }

    [Fact]
    public void Each_candidate_is_tried_once()
    {
        var disk = new FakeDisk();
        var search = new GameSearch([SteamRoot, SteamRoot + Path.DirectorySeparatorChar], [SteamRoot, SteamRoot], []);

        var candidates = GameFolders.Candidates(search, disk).ToList();

        Assert.Equal(candidates.Distinct().Count(), candidates.Count);
        Assert.Equal(SteamRoot, candidates[0]);
    }

    [Theory]
    [InlineData(".steam", "steam")] // native client
    [InlineData(".local", "share", "Steam")] // native client, newer layout
    [InlineData(".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")] // Flatpak
    [InlineData("snap", "steam", "common", ".local", "share", "Steam")] // Snap
    public void Off_Windows_the_game_is_found_under_each_Steam_clients_folder(params string[] steam)
    {
        var home = Path.Combine("home", "player");
        var root = Path.Combine([home, .. steam]);
        var disk = new FakeDisk();
        disk.Game(root, "steamapps", "common", "Skyrim Special Edition");

        var search = new GameSearch([], GameFolders.LinuxSteamRoots(home), []);

        Assert.Equal(Data(root, "steamapps", "common", "Skyrim Special Edition"), GameFolders.FindDataFolder(search, disk));
    }

    [Fact]
    public void The_default_saves_folder_is_the_Proton_prefixs_off_Windows_only()
    {
        var documents = Path.Combine("home", "player", "Documents");
        var home = GameFolders.SavesFolder(documents);
        var proton = Path.Combine(
            SteamRoot, "steamapps", "compatdata", "489830", "pfx", "drive_c", "users", "steamuser", "Documents",
            "My Games", "Skyrim Special Edition", "Saves");
        var disk = new FakeDisk();

        Assert.Equal(home, GameFolders.DefaultSavesFolder(windows: false, [SteamRoot], documents, disk)); // no prefix yet
        disk.Folders.Add(proton);
        Assert.Equal(proton, GameFolders.DefaultSavesFolder(windows: false, [SteamRoot], documents, disk));
        Assert.Equal(home, GameFolders.DefaultSavesFolder(windows: true, [SteamRoot], documents, disk));
    }

    [Fact]
    public void Windows_registry_values_name_this_games_Steam_and_GOG_entries()
    {
        var keys = GameFolders.WindowsGameFolderValues.Select(v => v.Key).ToList();

        Assert.Equal(2, keys.Count(k => k.EndsWith(@"\Steam App 489830", StringComparison.Ordinal)));
        Assert.Equal(2, keys.Count(k => k.EndsWith(@"\GOG.com\Games\1711230643", StringComparison.Ordinal)));
        Assert.Equal(2, keys.Count(k => k.EndsWith(@"\Bethesda Softworks\Skyrim Special Edition", StringComparison.Ordinal)));
        Assert.All(GameFolders.WindowsGameFolderValues, v => Assert.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\", v.Key, StringComparison.Ordinal));
        Assert.Equal((@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"), GameFolders.WindowsSteamRootValues[0]); // the current Steam folder first
    }
}

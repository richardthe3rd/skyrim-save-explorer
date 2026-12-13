using System.Text.RegularExpressions;

namespace EssExplorer.Core.Library;

/// <summary>
/// What a platform knows about where the game might be. The desktop app fills it from the registry
/// and the drives; another host (such as a browser build) can leave it empty and ask the user.
/// </summary>
/// <param name="GameFolders">Game folders a store or installer recorded (registry values).</param>
/// <param name="SteamRoots">Steam client folders.</param>
/// <param name="SearchRoots">Folders to look under for the usual install folder names (drive roots).</param>
public sealed record GameSearch(IReadOnlyList<string> GameFolders, IReadOnlyList<string> SteamRoots, IReadOnlyList<string> SearchRoots);

/// <summary>The result of a Data folder search.</summary>
/// <param name="Folder">The Data folder found, or null.</param>
/// <param name="FoundBy">Which kind of place it was found in, in words; null when not found.</param>
/// <param name="Tried">How many game folders were looked at.</param>
public sealed record DataFolderSearch(string? Folder, string? FoundBy, int Tried);

/// <summary>The file system calls the search needs; every call returns null or empty instead of failing.</summary>
public interface IFolderProbe
{
    string? ReadText(string path);

    bool FileExists(string path);

    IEnumerable<string> Subfolders(string path);
}

/// <summary>Where Skyrim Special Edition keeps saves and game data, worked out without the registry.</summary>
public static partial class GameFolders
{
    /// <summary>The Steam app ID of Skyrim Special Edition (AE is the same app).</summary>
    public const string SkyrimSeAppId = "489830";

    /// <summary>The GOG product ID of Skyrim Anniversary Edition, which names its registry key.</summary>
    public const string SkyrimGogId = "1711230643";

    /// <summary>
    /// The default saves folder: <c>Documents\My Games\Skyrim Special Edition\Saves</c>.
    /// <paramref name="documents"/> should come from the OS, so a Documents folder redirected to
    /// OneDrive is followed.
    /// </summary>
    public static string SavesFolder(string documents) =>
        Path.Combine(documents, "My Games", "Skyrim Special Edition", "Saves");

    /// <summary>
    /// Registry values (full key, value name) where installers record the game's folder on Windows: the
    /// Bethesda launcher's "Installed Path", Steam's uninstall entry for app 489830, and GOG's product key,
    /// each under both the 32-bit (WOW6432Node) and 64-bit views.
    /// </summary>
    public static IReadOnlyList<(string Key, string Name)> WindowsGameFolderValues { get; } =
    [
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim Special Edition", "Installed Path"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\Bethesda Softworks\Skyrim Special Edition", "Installed Path"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + SkyrimSeAppId, "InstallLocation"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + SkyrimSeAppId, "InstallLocation"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\GOG.com\Games\" + SkyrimGogId, "path"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\GOG.com\Games\" + SkyrimGogId, "path"),
    ];

    /// <summary>
    /// Registry values holding the Steam client's folder on Windows: HKCU's "SteamPath" first (the current
    /// folder, written with forward slashes), then the installer's "InstallPath" in HKLM.
    /// </summary>
    public static IReadOnlyList<(string Key, string Name)> WindowsSteamRootValues { get; } =
    [
        (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
        (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath"),
    ];

    /// <summary>
    /// The Steam client folders to try off Windows, under the home folder <paramref name="home"/>: the native
    /// client (~/.steam/steam, ~/.local/share/Steam), then the Flatpak and Snap packages. Heuristic: the
    /// clients' usual places; one that does not exist simply holds nothing.
    /// </summary>
    public static IReadOnlyList<string> LinuxSteamRoots(string home) =>
    [
        Path.Combine(home, ".steam", "steam"),
        Path.Combine(home, ".local", "share", "Steam"),
        Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
        Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"),
    ];

    /// <summary>
    /// The saves folder to open first. Off Windows the game runs under Proton, which keeps its Documents
    /// folder inside the game's Wine prefix (<see cref="ProtonSavesFolder"/>); <paramref name="documents"/>
    /// is used on Windows, and as the fallback when no prefix holds saves.
    /// </summary>
    public static string DefaultSavesFolder(bool windows, IEnumerable<string> steamRoots, string documents, IFolderProbe probe) =>
        (windows ? null : ProtonSavesFolder(steamRoots, probe)) ?? SavesFolder(documents);

    /// <summary>
    /// The saves folder inside Steam Play's (Proton's) Wine prefix for the game, when one exists:
    /// <c>steamapps/compatdata/489830/pfx/drive_c/users/steamuser/Documents/My Games/Skyrim Special
    /// Edition/Saves</c>, looked for in each Steam library (from libraryfolders.vdf) and then each
    /// Steam root. Heuristic: these are Proton's usual names (older prefixes use "My Documents"); null
    /// when none of them holds a Saves folder, so the caller falls back to <see cref="SavesFolder"/>.
    /// </summary>
    public static string? ProtonSavesFolder(IEnumerable<string> steamRoots, IFolderProbe probe)
    {
        ArgumentNullException.ThrowIfNull(steamRoots);
        ArgumentNullException.ThrowIfNull(probe);
        foreach (var root in steamRoots)
        {
            var vdf = probe.ReadText(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
            foreach (var library in (vdf is null ? [] : LibraryFolders(vdf)).Append(root))
            {
                var user = Path.Combine(library, "steamapps", "compatdata", SkyrimSeAppId, "pfx", "drive_c", "users", "steamuser");
                foreach (var documents in new[] { "Documents", "My Documents" })
                {
                    var saves = SavesFolder(Path.Combine(user, documents));
                    if (probe.Subfolders(Path.GetDirectoryName(saves)!).Contains(saves, StringComparer.Ordinal))
                    {
                        return saves;
                    }
                }
            }
        }

        return null;
    }

    [GeneratedRegex(@"""path""\s+""(?<path>(?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex PathEntry();

    [GeneratedRegex(@"""apps""\s*\{(?<apps>[^{}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex AppsBlock();

    /// <summary>
    /// Steam library folders from <c>steamapps\libraryfolders.vdf</c>, in file order. A library whose
    /// "apps" block lists <see cref="SkyrimSeAppId"/> comes first.
    /// </summary>
    public static IReadOnlyList<string> LibraryFolders(string vdf)
    {
        ArgumentNullException.ThrowIfNull(vdf);
        var paths = PathEntry().Matches(vdf);
        var result = new List<(string Path, bool HasSkyrim)>();
        for (var i = 0; i < paths.Count; i++)
        {
            var end = i + 1 < paths.Count ? paths[i + 1].Index : vdf.Length;
            var section = vdf[paths[i].Index..end];
            var apps = AppsBlock().Match(section);
            var hasSkyrim = apps.Success && apps.Groups["apps"].Value.Contains('"' + SkyrimSeAppId + '"', StringComparison.Ordinal);
            result.Add((Unescape(paths[i].Groups["path"].Value), hasSkyrim));
        }

        return [.. result.OrderByDescending(r => r.HasSkyrim).Select(r => r.Path)];
    }

    /// <summary>The game's master file; a Data folder counts only when it holds this.</summary>
    public const string MasterFile = "Skyrim.esm";

    /// <summary>The game folder's name under <c>steamapps\common</c> unless the app manifest says otherwise.</summary>
    public const string SteamFolderName = "Skyrim Special Edition";

    // Folder names seen under a drive root or a home folder (heuristic: these are the installers'
    // defaults and the names guides recommend, not an exhaustive list).
    private static readonly string[] SteamUnderRoot =
        [@"Program Files (x86)\Steam", @"Program Files\Steam", "Steam", "SteamLibrary", @"Games\Steam", @"Games\SteamLibrary"];

    private static readonly string[] GameUnderRoot =
    [
        @"Program Files (x86)\GOG Galaxy\Games\Skyrim Anniversary Edition",
        @"Program Files (x86)\GOG Galaxy\Games\Skyrim Special Edition",
        @"GOG Games\Skyrim Anniversary Edition",
        @"Games\GOG\Skyrim Anniversary Edition",
    ];

    /// <summary>
    /// The game's Data folder: the first candidate whose Data folder holds <see cref="MasterFile"/>.
    /// Tried in order: game folders the platform recorded (registry), each Steam library (from
    /// libraryfolders.vdf, using the app manifest's install folder), then the usual folder names
    /// under each search root (drive roots), including Game Pass's XboxGames folder (heuristic).
    /// </summary>
    public static string? FindDataFolder(GameSearch search, IFolderProbe probe) => Search(search, probe).Folder;

    /// <summary>As <see cref="FindDataFolder"/>, saying which kind of place it was found in and how many were tried.</summary>
    public static DataFolderSearch Search(GameSearch search, IFolderProbe probe)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(probe);
        var tried = 0;
        foreach (var (game, source) in Sources(search, probe))
        {
            tried++;
            var data = Path.Combine(game, "Data");
            if (probe.FileExists(Path.Combine(data, MasterFile)))
            {
                return new DataFolderSearch(data, source, tried);
            }
        }

        return new DataFolderSearch(null, null, tried);
    }

    /// <summary>Game folders to try, in order, without duplicates (see <see cref="FindDataFolder"/>).</summary>
    public static IEnumerable<string> Candidates(GameSearch search, IFolderProbe probe)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(probe);
        return Sources(search, probe).Select(c => c.Game);
    }

    private static IEnumerable<(string Game, string Source)> Sources(GameSearch search, IFolderProbe probe)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (game, source) in All())
        {
            if (!string.IsNullOrWhiteSpace(game) && seen.Add(Path.TrimEndingDirectorySeparator(game)))
            {
                yield return (game, source);
            }
        }

        IEnumerable<(string, string)> All()
        {
            foreach (var game in search.GameFolders)
            {
                yield return (game, "a game folder the platform recorded (registry)");
            }

            var steamRoots = search.SteamRoots.Select(r => (r, "the Steam folder"))
                .Concat(search.SearchRoots.SelectMany(r => SteamUnderRoot.Select(s => (Join(r, s), "a usual Steam folder name under a drive (heuristic)"))));
            foreach (var (root, kind) in steamRoots)
            {
                var vdf = probe.ReadText(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
                foreach (var library in vdf is null ? [] : LibraryFolders(vdf))
                {
                    yield return (SteamGameFolder(library, probe), $"a Steam library listed in libraryfolders.vdf of {kind}");
                }

                yield return (SteamGameFolder(root, probe), kind);
            }

            foreach (var root in search.SearchRoots)
            {
                foreach (var game in GameUnderRoot)
                {
                    yield return (Join(root, game), "a usual GOG folder name under a drive (heuristic)");
                }

                foreach (var xbox in probe.Subfolders(Path.Combine(root, "XboxGames")).Where(f => Path.GetFileName(f).Contains("Skyrim", StringComparison.OrdinalIgnoreCase)))
                {
                    yield return (Path.Combine(xbox, "Content"), "a Game Pass XboxGames folder (heuristic)");
                }
            }
        }
    }

    [GeneratedRegex(@"""installdir""\s+""(?<dir>[^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex InstallDir();

    /// <summary>The game folder in a Steam library: <c>steamapps\common\</c> + the manifest's installdir.</summary>
    public static string SteamGameFolder(string library, IFolderProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var manifest = probe.ReadText(Path.Combine(library, "steamapps", $"appmanifest_{SkyrimSeAppId}.acf"));
        var dir = manifest is null ? null : InstallDir().Match(manifest) is { Success: true } m ? m.Groups["dir"].Value : null;
        return Path.Combine(library, "steamapps", "common", string.IsNullOrEmpty(dir) ? SteamFolderName : dir);
    }

    // The relative names above use backslashes; on Linux they become separate folders.
    private static string Join(string root, string relative) =>
        Path.Combine([root, .. relative.Split('\\')]);

    private static string Unescape(string s) => s.Replace(@"\\", @"\", StringComparison.Ordinal);
}

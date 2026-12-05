using System.Runtime.Versioning;
using EssExplorer.Core.Library;
using Microsoft.Win32;

namespace EssExplorer.App.Services;

/// <summary>Finds the default saves folder and the game's Data folder on this machine.</summary>
public interface IGameLocator
{
    string DefaultSavesFolder { get; }

    /// <summary>Look for the game's Data folder, saying where it was found (for the diagnostics report).</summary>
    DataFolderSearch FindDataFolder();
}

/// <summary>
/// Saves: Documents (as the OS reports it, so OneDrive redirection is followed) \My Games\Skyrim
/// Special Edition\Saves; on Linux, the same folder inside the game's Proton prefix when there is one
/// (see <see cref="GameFolders.ProtonSavesFolder"/>). Game data: see <see cref="GameFolders.FindDataFolder"/>; this class only
/// gathers what the machine knows. Windows: the install folders the registry records (Bethesda's key,
/// Steam's uninstall entry, GOG), the Steam client folder, and every fixed drive. Linux: the Steam
/// folders of the native, Flatpak and Snap clients (the game runs under Proton there).
/// </summary>
public sealed class GameLocator : IGameLocator
{
    // Off Windows the game runs under Proton, which keeps its Documents folder inside the game's Wine
    // prefix; the home Documents folder is only the fallback.
    public string DefaultSavesFolder =>
        (OperatingSystem.IsWindows() ? null : GameFolders.ProtonSavesFolder(Search().SteamRoots, new DiskProbe()))
        ?? GameFolders.SavesFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

    public DataFolderSearch FindDataFolder() => GameFolders.Search(Search(), new DiskProbe());

    private static GameSearch Search()
    {
        if (OperatingSystem.IsWindows())
        {
            return new GameSearch(WindowsGameFolders(), WindowsSteamRoots(), FixedDrives());
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new GameSearch(
            [],
            [
                Path.Combine(home, ".steam", "steam"),
                Path.Combine(home, ".local", "share", "Steam"),
                Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
                Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"),
            ],
            []);
    }

    [SupportedOSPlatform("windows")]
    private static List<string> WindowsGameFolders() =>
        Values(
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim Special Edition", "Installed Path"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Bethesda Softworks\Skyrim Special Edition", "Installed Path"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + GameFolders.SkyrimSeAppId, "InstallLocation"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + GameFolders.SkyrimSeAppId, "InstallLocation"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\GOG.com\Games\" + GameFolders.SkyrimGogId, "path"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\GOG.com\Games\" + GameFolders.SkyrimGogId, "path"));

    // HKCU holds the current Steam folder (forward slashes); HKLM is written by the installer.
    [SupportedOSPlatform("windows")]
    private static List<string> WindowsSteamRoots() =>
        Values(
            (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath"));

    [SupportedOSPlatform("windows")]
    private static List<string> Values(params (string Key, string Name)[] entries)
    {
        var result = new List<string>();
        foreach (var (key, name) in entries)
        {
            try
            {
                if (Registry.GetValue(key, name, null) is string { Length: > 0 } value)
                {
                    result.Add(Path.GetFullPath(value));
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or IOException or ArgumentException or UnauthorizedAccessException)
            {
                // An unreadable or malformed value is skipped; the other places are still tried.
            }
        }

        return result;
    }

    private static List<string> FixedDrives()
    {
        try
        {
            return [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName)];
        }
        catch (IOException)
        {
            return [];
        }
    }

    private sealed class DiskProbe : IFolderProbe
    {
        public string? ReadText(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        public bool FileExists(string path) => File.Exists(path);

        public IEnumerable<string> Subfolders(string path)
        {
            try
            {
                return Directory.Exists(path) ? Directory.GetDirectories(path) : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return [];
            }
        }
    }
}

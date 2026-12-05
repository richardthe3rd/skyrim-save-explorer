using EssExplorer.Core.GameData;

namespace EssExplorer.App.Services;

/// <summary>
/// A Data folder on disk. Desktop only: Core reads game files through <see cref="IDataFiles"/>, so a
/// browser build can serve files the user picked instead. Paths come from untrusted saves (the plugin
/// list), so a path that would leave the folder (<c>..</c>, a drive or a rooted part) is not found.
/// </summary>
public sealed class FolderDataFiles(string folder) : IDataFiles
{
    public string Folder { get; } = folder;

    public Stream? Open(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var parts = relativePath.Split('\\', '/');
        if (!parts.All(IsPlainName))
        {
            return null;
        }

        var path = Find(parts);
        return path is null ? null : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
    }

    // One file or folder name: not empty, not "." or "..", no drive (":") and no characters a file name cannot hold.
    private static bool IsPlainName(string part) =>
        part.Length > 0 && part != "." && part != ".." && !part.Contains(':', StringComparison.Ordinal)
        && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !Path.IsPathRooted(part);

    // Exact path first; otherwise each part is matched ignoring case (Linux file systems are case-sensitive).
    private string? Find(string[] parts)
    {
        var exact = Path.Combine([Folder, .. parts]);
        if (File.Exists(exact))
        {
            return exact;
        }

        var current = Folder;
        for (var i = 0; i < parts.Length; i++)
        {
            if (!Directory.Exists(current))
            {
                return null;
            }

            var entries = i == parts.Length - 1 ? Directory.EnumerateFiles(current) : Directory.EnumerateDirectories(current);
            var match = entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e), parts[i], StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return null;
            }

            current = match;
        }

        return current;
    }
}

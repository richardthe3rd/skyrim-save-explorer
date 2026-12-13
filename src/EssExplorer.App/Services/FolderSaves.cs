using EssExplorer.Core.Library;

namespace EssExplorer.App.Services;

/// <summary>
/// The saves in a folder on disk (not its subfolders); a save's key is its full path. Desktop only:
/// Core lists and reads saves through <see cref="ISaveSource"/>, so a browser build can offer the files a
/// user picked instead. A missing folder has no saves.
/// </summary>
public sealed class FolderSaves(string folder) : ISaveSource
{
    public string Folder { get; } = folder;

    public IReadOnlyList<string> List() => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.ess") : [];

    public Stream Open(string key) => File.OpenRead(key);

    public SaveStamp? Stamp(string key)
    {
        var info = new FileInfo(key);
        return info.Exists ? new SaveStamp(info.Length, info.LastWriteTimeUtc) : null;
    }
}

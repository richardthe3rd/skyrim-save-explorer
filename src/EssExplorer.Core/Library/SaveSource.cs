namespace EssExplorer.Core.Library;

/// <summary>
/// What a cache can tell of a save file's version: its size and when it was last written (UTC).
/// A file that changes keeps neither, in practice; one that is replaced in the same second with the same
/// size would be missed (heuristic).
/// </summary>
public readonly record struct SaveStamp(long Length, DateTime WrittenUtc);

/// <summary>
/// Where saves come from: a folder on the desktop; the files a user picked or dropped in a browser build.
/// Each save is known by a key, which the rest of the app uses as the save's path (on the desktop it is
/// the file's full path, so it can be shown in the folder).
/// </summary>
public interface ISaveSource
{
    /// <summary>The keys of the saves (.ess) on offer, in no particular order. Failing to list is reported as itself (IOException and so on).</summary>
    IReadOnlyList<string> List();

    /// <summary>Open a save for reading: one this source listed, or one the user opened on its own.</summary>
    Stream Open(string key);

    /// <summary>The save's version now, or null when it is gone.</summary>
    SaveStamp? Stamp(string key);
}

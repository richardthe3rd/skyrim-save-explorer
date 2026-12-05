namespace EssExplorer.Core.GameData;

/// <summary>
/// The game's Data folder as the readers see it: files opened by their path relative to Data
/// (for example <c>Strings\Skyrim_English.STRINGS</c>). The desktop app opens files on disk; another
/// host can serve files the user picked. Names are matched without regard to case, as Windows does.
/// </summary>
public interface IDataFiles
{
    /// <summary>A readable stream for <paramref name="relativePath"/>, or null if there is no such file.</summary>
    Stream? Open(string relativePath);
}

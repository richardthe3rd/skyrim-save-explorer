using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.Library;

/// <summary>One playthrough: the saves that share a character ID, newest first.</summary>
public sealed record Character(string Key, string Name, IReadOnlyList<SaveSummary> Saves)
{
    public SaveSummary Latest => Saves[0];
}

/// <summary>A file in the saves folder whose header could not be read.</summary>
public sealed record UnreadableSave(string Path, string Error);

/// <summary>The characters found in a saves folder, most recently played first.</summary>
public sealed record SaveCatalog(IReadOnlyList<Character> Characters, IReadOnlyList<UnreadableSave> Unreadable)
{
    public static readonly SaveCatalog Empty = new([], []);

    /// <summary>
    /// Read the header of every .ess file in <paramref name="folder"/> (not its subfolders) and group
    /// them by character. A missing folder gives an empty catalog.
    /// </summary>
    public static SaveCatalog Scan(string folder, CancellationToken cancel = default)
    {
        if (!Directory.Exists(folder))
        {
            return Empty;
        }

        // Headers are read in parallel: each is a small read at the start of a file, so a folder of
        // hundreds of saves is bound by file latency, not CPU. Group and the sort below make the
        // result independent of the order the reads finish in.
        // The listing is taken first, outside PLINQ, so a failure to list the folder (a network
        // folder gone, access denied) reaches the caller as itself rather than an AggregateException.
        var paths = Directory.GetFiles(folder, "*.ess");
        var results = paths
            .AsParallel()
            .WithCancellation(cancel)
            .Select(ReadOne)
            .ToList();
        var summaries = results.Select(r => r.Summary).OfType<SaveSummary>().ToList();
        var unreadable = results.Select(r => r.Unreadable).OfType<UnreadableSave>().ToList();
        unreadable.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new SaveCatalog(Group(summaries), unreadable);
    }

    private static (SaveSummary? Summary, UnreadableSave? Unreadable) ReadOne(string path)
    {
        try
        {
            return (SaveSummaryReader.Read(path), null);
        }
        catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
        {
            return (null, new UnreadableSave(path, e.Message));
        }
    }

    /// <summary>
    /// Group by the character ID in the file name, or by player name when the name does not carry
    /// one (a renamed file). Saves are ordered by the time in the header, newest first, and a
    /// character is named after its newest save.
    /// </summary>
    public static IReadOnlyList<Character> Group(IEnumerable<SaveSummary> summaries)
    {
        return
        [
            .. summaries
            .GroupBy(s => SaveFileName.TryParse(s.Path)?.CharacterId ?? "name:" + s.Header.PlayerName, StringComparer.Ordinal)
            .Select(g =>
            {
                var saves = g.OrderByDescending(s => s.Header.Filetime).ThenBy(s => s.Path, StringComparer.Ordinal).ToList();
                return new Character(g.Key, saves[0].Header.PlayerName, saves);
            })
            .OrderByDescending(c => c.Latest.Header.Filetime)
            .ThenBy(c => c.Key, StringComparer.Ordinal),
        ];
    }
}

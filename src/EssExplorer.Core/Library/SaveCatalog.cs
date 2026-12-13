using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.Library;

/// <summary>One playthrough: the saves that share a character ID, newest first.</summary>
public sealed record Character(string Key, string Name, IReadOnlyList<SaveSummary> Saves)
{
    public SaveSummary Latest => Saves[0];
}

/// <summary>A save whose header could not be read.</summary>
public sealed record UnreadableSave(string Path, string Error);

/// <summary>The characters found in a source of saves, most recently played first.</summary>
public sealed record SaveCatalog(IReadOnlyList<Character> Characters, IReadOnlyList<UnreadableSave> Unreadable)
{
    public static readonly SaveCatalog Empty = new([], []);

    /// <summary>
    /// Read the header of every save <paramref name="source"/> lists and group them by character.
    /// A source with no saves (on the desktop, a missing folder) gives <see cref="Empty"/>.
    /// </summary>
    public static SaveCatalog Scan(ISaveSource source, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        // The listing is taken first, outside PLINQ, so a failure to list (a network folder gone,
        // access denied) reaches the caller as itself rather than an AggregateException.
        var keys = source.List();
        if (keys.Count == 0)
        {
            return Empty;
        }

        // Headers are read in parallel: each is a small read at the start of a file, so a folder of
        // hundreds of saves is bound by file latency, not CPU. Group and the sort below make the
        // result independent of the order the reads finish in.
        var results = keys
            .AsParallel()
            .WithCancellation(cancel)
            .Select(key => ReadOne(source, key))
            .ToList();
        var summaries = results.Select(r => r.Summary).OfType<SaveSummary>().ToList();
        var unreadable = results.Select(r => r.Unreadable).OfType<UnreadableSave>().ToList();
        unreadable.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new SaveCatalog(Group(summaries), unreadable);
    }

    private static (SaveSummary? Summary, UnreadableSave? Unreadable) ReadOne(ISaveSource source, string key)
    {
        try
        {
            using var stream = source.Open(key);
            return (SaveSummaryReader.Read(stream, key), null);
        }
        catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
        {
            return (null, new UnreadableSave(key, e.Message));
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

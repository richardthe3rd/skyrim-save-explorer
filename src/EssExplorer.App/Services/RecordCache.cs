using System.Diagnostics.CodeAnalysis;
using EssExplorer.Core.Library;

namespace EssExplorer.App.Services;

/// <summary>
/// The last few values built from saves, so comparing a save with the one before it, or stepping
/// back through saves, does not decode a file twice. An entry is used only while the save's
/// <see cref="SaveStamp"/> is unchanged, and there is one entry per save. Thread-safe: values are built on
/// worker threads, and two callers asking for the same save at once share one build.
/// </summary>
/// <typeparam name="T">The value type (the app caches explorer records and Timeline points).</typeparam>
/// <param name="capacity">Entries kept; the least recently used goes first.</param>
/// <param name="stamp">A save's version now (<see cref="ISaveSource.Stamp"/>), or null when it is gone.</param>
// The annotation is what Lazy<T> asks of its T, for trimming: Lazy can make a T with its
// parameterless constructor, but only when given no factory, and this class always gives one.
public sealed class RecordCache<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(int capacity, Func<string, SaveStamp?> stamp)
    where T : class
{
    private readonly Lock gate = new();
    private readonly LinkedList<Entry> entries = [];

    /// <summary>Forget every record, for example when names should be read again.</summary>
    public void Clear()
    {
        lock (gate)
        {
            entries.Clear();
        }
    }

    public T GetOrAdd(string path, Func<string, T> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var now = stamp(path);
        Entry entry;
        lock (gate)
        {
            var node = entries.First;
            while (node is not null && node.Value.Path != path)
            {
                node = node.Next;
            }

            if (node is not null)
            {
                entries.Remove(node);
            }

            entry = node is not null && node.Value.Stamp == now
                ? node.Value
                : new Entry(path, now, new Lazy<T>(() => build(path), LazyThreadSafetyMode.ExecutionAndPublication));
            entries.AddFirst(entry);
            while (entries.Count > capacity)
            {
                entries.RemoveLast();
            }
        }

        try
        {
            return entry.Record.Value; // outside the lock: decoding takes a few hundred milliseconds
        }
        catch
        {
            lock (gate)
            {
                entries.Remove(entry); // a failed build is not kept: the next request tries again
            }

            throw;
        }
    }

    private sealed record Entry(string Path, SaveStamp? Stamp, Lazy<T> Record);
}

using System.Diagnostics.CodeAnalysis;

namespace EssExplorer.App.Services;

/// <summary>
/// The last few explorer records built, so comparing a save with the one before it, or stepping
/// back through saves, does not decode a file twice. An entry is used only while the file's size and
/// write time are unchanged, and there is one entry per file. Thread-safe: records are built on worker
/// threads, and two callers asking for the same file at once share one build.
/// </summary>
/// <typeparam name="T">The record type (the app caches <see cref="Core.Explorer.ExplorerRecord"/>).</typeparam>
// The annotation is what Lazy<T> asks of its T, for trimming: Lazy can make a T with its
// parameterless constructor, but only when given no factory, and this class always gives one.
public sealed class RecordCache<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(int capacity)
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
        var info = new FileInfo(path);
        var (length, written) = info.Exists ? (info.Length, info.LastWriteTimeUtc) : (-1L, DateTime.MinValue);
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

            entry = node is not null && node.Value.Length == length && node.Value.Written == written
                ? node.Value
                : new Entry(path, length, written, new Lazy<T>(() => build(path), LazyThreadSafetyMode.ExecutionAndPublication));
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

    private sealed record Entry(string Path, long Length, DateTime Written, Lazy<T> Record);
}

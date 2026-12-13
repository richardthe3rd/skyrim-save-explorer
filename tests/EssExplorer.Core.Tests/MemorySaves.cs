using EssExplorer.Core.Library;

namespace EssExplorer.Core.Tests;

/// <summary>Saves held in memory, by key, as a browser build might hold the files a user picked.</summary>
internal sealed class MemorySaves : Dictionary<string, byte[]>, ISaveSource
{
    public MemorySaves()
        : base(StringComparer.Ordinal)
    {
    }

    /// <summary>Keys listed whose open fails, as a file another program holds locked.</summary>
    public HashSet<string> Unopenable { get; } = new(StringComparer.Ordinal);

    public bool ListFails { get; init; }

    public IReadOnlyList<string> List() => ListFails ? throw new IOException("the source is gone") : [.. Keys, .. Unopenable];

    public Stream Open(string key) =>
        Unopenable.Contains(key) ? throw new IOException("locked") : new MemoryStream(this[key], writable: false);

    public SaveStamp? Stamp(string key) => TryGetValue(key, out var bytes) ? new SaveStamp(bytes.Length, DateTime.UnixEpoch) : null;
}

using System.Collections.Concurrent;

namespace EssExplorer.Core.GameData;

/// <summary>
/// Plugins read from one Data folder, kept so that a save with another load order does not read them
/// again: saves made before and after a Creation Club plugin was added share Skyrim.esm and the rest. A
/// plugin is kept as read, before its form IDs are renumbered, so the same read serves every load order
/// (see <see cref="PluginFormNames.Load"/>). A plugin that could not be read is not kept, so the next load
/// order tries it again. Thread-safe: two load orders read at once share one read of each plugin.
/// </summary>
/// <remarks>
/// A plugin is read through the files of the first load order that asks for it, so its strings files come
/// from that load order's archives. Every load order that holds the plugin also holds its own archive and
/// the base game's (see <see cref="GameDataFiles.WithArchives"/>), so a read could differ only if the
/// strings file were in another plugin's archive.
/// The cache does not notice a plugin changed on disk; make a new one to read the folder again.
/// </remarks>
public sealed class PluginCache
{
    private readonly ConcurrentDictionary<string, Lazy<PluginFormNames.PluginRead>> reads = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The number of plugins kept.</summary>
    public int Count => reads.Count;

    internal PluginFormNames.PluginRead GetOrRead(string plugin, IDataFiles files, string language)
    {
        var key = plugin + "|" + language;
        var entry = reads.GetOrAdd(key, _ => new Lazy<PluginFormNames.PluginRead>(
            () => PluginFormNames.PluginRead.From(plugin, files, language), LazyThreadSafetyMode.ExecutionAndPublication));
        var read = entry.Value;
        if (read.Status.Result == PluginReadResult.Failed)
        {
            reads.TryRemove(new KeyValuePair<string, Lazy<PluginFormNames.PluginRead>>(key, entry));
        }

        return read;
    }
}

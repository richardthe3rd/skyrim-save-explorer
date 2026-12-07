using System.Collections.Concurrent;
using EssExplorer.Core.Explorer;
using EssExplorer.Core.GameData;

namespace EssExplorer.App.Services;

/// <summary>
/// Names for a save: the game's own plugins (read from the Data folder for the save's load order),
/// then the editor ID of a record the plugins hold without a name, marked "(editor ID)". With no Data
/// folder there are no names, and forms show as their IDs. Each plugin is read once per Data folder
/// (<see cref="PluginCache"/>), so saves whose load orders differ by a plugin or two share Skyrim.esm and the
/// rest; the names of the last few load orders are kept. Thread-safe, since records are built on worker threads.
/// </summary>
public sealed class GameNames(Func<string?> dataFolder, string language = "English")
{
    /// <summary>The strings files' language, as in <c>Skyrim_English.STRINGS</c>.</summary>
    public string Language => language;

    /// <summary>
    /// Load orders kept. Each holds its own copy of the names, so not every load order met is kept: the shown
    /// save's and the one before it (Changes) are what is asked for most. Another is made again from the
    /// plugins already read, which takes no file reads.
    /// </summary>
    internal const int LoadOrdersKept = 4;

    private readonly ConcurrentDictionary<string, PluginCache> pluginReads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock gate = new();
    private readonly LinkedList<(string Key, Lazy<PluginFormNames> Names)> loaded = [];

    /// <summary>The plugins read from <paramref name="folder"/> so far, or null if none were.</summary>
    internal PluginCache? Plugins(string folder) => pluginReads.TryGetValue(folder, out var cache) ? cache : null;

    /// <summary>The names for a save with these plugin lists.</summary>
    public IFormNames For(IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(lightPlugins);
        return Game(plugins, lightPlugins) is { } game
            ? new LayeredFormNames(game, game.EditorIds)
            : NoGameData.Instance;
    }

    /// <summary>Ingredient effect names from the plugins, or null when there is no Data folder or none was read.</summary>
    public IIngredientEffects? IngredientEffects(IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins) =>
        Game(plugins, lightPlugins) is { IngredientCount: > 0 } game ? game : null;

    /// <summary>Quest objective text from the plugins, or null when there is no Data folder or none was read.</summary>
    public IQuestObjectives? Objectives(IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins) =>
        Game(plugins, lightPlugins) is { ObjectiveCount: > 0 } game ? game : null;

    /// <summary>Map marker positions from the plugins, or null when there is no Data folder or none was read.</summary>
    public IMapMarkers? Markers(IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins) =>
        Game(plugins, lightPlugins) is { MarkerCount: > 0 } game ? game : null;

    /// <summary>The plugins' own names, or null when there is no Data folder.</summary>
    public PluginFormNames? Game(IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(lightPlugins);
        if (dataFolder() is not { } folder)
        {
            return null;
        }

        var key = string.Join('|', [folder, .. plugins, "*", .. lightPlugins]);
        var cache = pluginReads.GetOrAdd(folder, _ => new PluginCache());
        Lazy<PluginFormNames> entry;
        lock (gate)
        {
            var node = loaded.First;
            while (node is not null && !string.Equals(node.Value.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                node = node.Next;
            }

            if (node is null)
            {
                entry = new Lazy<PluginFormNames>(
                    () => PluginFormNames.Load(plugins, lightPlugins, GameDataFiles.WithArchives(new FolderDataFiles(folder), plugins.Concat(lightPlugins)), Language, cache),
                    LazyThreadSafetyMode.ExecutionAndPublication);
                loaded.AddFirst((key, entry));
                while (loaded.Count > LoadOrdersKept)
                {
                    loaded.RemoveLast();
                }
            }
            else
            {
                entry = node.Value.Names;
                loaded.Remove(node);
                loaded.AddFirst(node);
            }
        }

        try
        {
            return entry.Value; // outside the lock: reading the plugins the first time takes a while
        }
        catch
        {
            // The Lazy keeps its exception: drop it so the next save with this load order tries again.
            lock (gate)
            {
                for (var node = loaded.First; node is not null; node = node.Next)
                {
                    if (ReferenceEquals(node.Value.Names, entry))
                    {
                        loaded.Remove(node);
                        break;
                    }
                }
            }

            throw;
        }
    }

    /// <summary>Forget what was read, for example after the Data folder changes.</summary>
    public void Clear()
    {
        lock (gate)
        {
            loaded.Clear();
        }

        pluginReads.Clear();
    }
}

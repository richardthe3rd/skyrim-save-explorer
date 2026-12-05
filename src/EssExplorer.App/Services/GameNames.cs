using System.Collections.Concurrent;
using EssExplorer.Core.Explorer;
using EssExplorer.Core.GameData;

namespace EssExplorer.App.Services;

/// <summary>
/// Names for a save: the game's own plugins (read from the Data folder for the save's load order),
/// then the editor ID of a record the plugins hold without a name, marked "(editor ID)". With no Data
/// folder there are no names, and forms show as their IDs. Each load order is read once and kept; thread-safe, since records are
/// built on worker threads.
/// </summary>
public sealed class GameNames(Func<string?> dataFolder, string language = "English")
{
    /// <summary>The strings files' language, as in <c>Skyrim_English.STRINGS</c>.</summary>
    public string Language => language;

    private readonly ConcurrentDictionary<string, Lazy<PluginFormNames>> loaded = new(StringComparer.OrdinalIgnoreCase);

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
        var entry = loaded.GetOrAdd(key, _ => new Lazy<PluginFormNames>(
            () => PluginFormNames.Load(plugins, lightPlugins, GameDataFiles.WithArchives(new FolderDataFiles(folder), plugins.Concat(lightPlugins)), Language),
            LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return entry.Value;
        }
        catch
        {
            // The Lazy keeps its exception: drop it so the next save with this load order tries again.
            loaded.TryRemove(new KeyValuePair<string, Lazy<PluginFormNames>>(key, entry));
            throw;
        }
    }

    /// <summary>Forget what was read, for example after the Data folder changes.</summary>
    public void Clear() => loaded.Clear();
}

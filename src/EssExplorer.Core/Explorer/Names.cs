namespace EssExplorer.Core.Explorer;

/// <summary>
/// Turns form IDs into display names. The app ships no name tables: names come from the game's own
/// plugin files (see <c>PluginFormNames</c>), and a form they do not name shows as its form ID.
/// </summary>
public interface IFormNames
{
    /// <summary>The name for <paramref name="formId"/>, or null if unknown.</summary>
    string? Name(uint formId);
}

/// <summary>Quest objective text, from the game's quest records.</summary>
public interface IQuestObjectives
{
    /// <summary>
    /// The text of objective <paramref name="index"/> of quest <paramref name="questId"/> (a
    /// load-order form ID), or null if unknown. Text can hold the game's alias tags, such as
    /// <c>&lt;Alias=Target&gt;</c>, which are filled in at run time.
    /// </summary>
    string? Objective(uint questId, int index);
}

/// <summary>Where the game's files place map markers.</summary>
public interface IMapMarkers
{
    /// <summary>
    /// The world (a load-order WRLD form ID) and position of map marker reference
    /// <paramref name="refId"/> (a load-order form ID), as placed in the game's files; null if unknown.
    /// </summary>
    (uint World, double X, double Y)? MarkerPosition(uint refId);

    /// <summary>
    /// The world location marker reference (load-order form ID) of location <paramref name="locationId"/>
    /// (an LCTN's MNAM field); null if unknown.
    /// </summary>
    uint? LocationMarker(uint locationId);
}

/// <summary>The groups the game's inventory shows items in, in its order.</summary>
public enum ItemGroup
{
    Weapons,
    Apparel,
    Potions,
    Scrolls,
    Food,
    Ingredients,
    Books,
    Keys,
    Misc,
}

/// <summary>
/// An item's inventory group, and its base value and weight from the game's files. Value is null where the game
/// works it out at run time (a potion without a manual value) or the source does not give it; Weight is null where
/// the source does not give it. In the game an enchanted item or a filled soul gem is worth more than its base value.
/// </summary>
public readonly record struct ItemInfo(ItemGroup Group, uint? Value, float? Weight);

/// <summary>What the game's files say about items.</summary>
public interface IItemInfo
{
    /// <summary>The item <paramref name="formId"/> (a load-order form ID), or null if unknown.</summary>
    ItemInfo? Item(uint formId);
}

/// <summary>Several item sources, the first that knows a form ID wins.</summary>
public sealed class LayeredItemInfo(params IItemInfo[] sources) : IItemInfo
{
    public ItemInfo? Item(uint formId)
    {
        foreach (var source in sources)
        {
            if (source.Item(formId) is { } i)
            {
                return i;
            }
        }

        return null;
    }
}

/// <summary>Several name sources, the first that knows a form ID wins.</summary>
public sealed class LayeredFormNames(params IFormNames[] sources) : IFormNames
{
    public string? Name(uint formId)
    {
        foreach (var source in sources)
        {
            if (source.Name(formId) is { } n)
            {
                return n;
            }
        }

        return null;
    }
}

/// <summary>Ingredient effect names, from the game's files.</summary>
public interface IIngredientEffects
{
    /// <summary>
    /// The effect names of ingredient <paramref name="formId"/> (a load-order form ID), in the order of the save's
    /// known-effects mask (bit 0 = effect 1); null if unknown.
    /// </summary>
    string[]? Effects(uint formId);
}

/// <summary>No names, item data or effects: what the explorer shows when the game's files are not read.</summary>
public sealed class NoGameData : IFormNames, IItemInfo, IIngredientEffects
{
    public static NoGameData Instance { get; } = new();

    private NoGameData()
    {
    }

    public string? Name(uint formId) => null;

    public ItemInfo? Item(uint formId) => null;

    public string[]? Effects(uint formId) => null;
}

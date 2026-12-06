using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

/// <summary>One of an ingredient's four effects. <paramref name="Match"/>: it is the effect being filtered on.</summary>
public sealed record EffectChip(string Name, bool Known, bool Match)
{
    public string AccessibleName => Name + (Known ? ", known" : ", not known") + (Match ? ", matches the filter" : "");
}

public sealed record IngredientRow(string Name, string Held, IReadOnlyList<EffectChip> Effects, string FormId, bool Unnamed);

public sealed record MadeItem(string Effects, string Detail);

public sealed record MadeGroup(string Title, IReadOnlyList<MadeItem> Items);

/// <summary>
/// The Alchemy tab: the effects the player has learned for each ingredient (explorer record
/// <c>ingredients_known</c>, a heuristic reading) and the potions, poisons and enchantments the player made.
/// </summary>
public sealed partial class AlchemyViewModel : ObservableObject
{
    public const string AnyEffect = "Any effect";

    private static readonly (string Key, string Title)[] MadeKinds =
    [
        ("potion", "Potions"), ("poison", "Poisons"), ("armourEnch", "Armour enchantments"), ("weaponEnch", "Weapon enchantments"),
    ];

    private readonly IReadOnlyList<KnownIngredient> ingredients;
    private readonly Dictionary<string, long> held;

    public AlchemyViewModel(ExplorerRecord record, string playerName)
    {
        ArgumentNullException.ThrowIfNull(record);
        held = [];
        foreach (var stack in record.Inventory.Where(s => s.Count > 0))
        {
            held[stack.Id] = held.GetValueOrDefault(stack.Id) + stack.Count;
        }

        ingredients = record.IngredientsKnown;
        var effects = ingredients.SelectMany(i => i.Effects).ToList();
        EffectFilters = [AnyEffect, .. effects.Select(e => e.Name).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        var known = effects.Count(e => e.Known);
        Summary = $"{known} of {effects.Count} effects known across {ingredients.Count} ingredients";

        Made = [.. MadeKinds
            .Select(k => (k.Title, Items: record.PlayerMade.GetValueOrDefault(k.Key) ?? []))
            .Where(k => k.Items.Count > 0)
            .Select(k => new MadeGroup($"{k.Title} ({k.Items.Count})", [.. k.Items.Select(MadeRow)]))];
        MadeTitle = $"Made by {playerName}: " + string.Join(", ", Made.Select(g => g.Title.ToLower(CultureInfo.CurrentCulture)));
        Refresh();
    }

    public static string Help =>
        "Ingredients the save has a record for, with the effects the player has learned (filled) and not yet learned " +
        "(outlined). Effect names and order come from UESP's ingredient list. Which effects are learned is a heuristic " +
        "reading of the ingredient's change record, worked out from one playthrough's saves and not documented. " +
        "Held is the count in the player's own inventory.";

    public static string MadeHelp =>
        "Potions, poisons and enchantments the player created, from the save's table of player-made items " +
        "(documented). Magnitude and duration are the game's stored values.";

    public bool HasIngredients => ingredients.Count > 0;

    public bool HasMade => Made.Count > 0;

    public bool IsEmpty => !HasIngredients && !HasMade;

    /// <summary>What the tab says when there is nothing to show.</summary>
    public static EmptyState Nothing { get; } = new("Nothing learned yet", "The save records no ingredient effects learned and no potions, poisons or enchantments made.");

    public string Summary { get; }

    public IReadOnlyList<string> EffectFilters { get; }

    public ObservableCollection<IngredientRow> Rows { get; } = [];

    public string MadeTitle { get; }

    public IReadOnlyList<MadeGroup> Made { get; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial string EffectFilter { get; set; } = AnyEffect;

    [ObservableProperty]
    public partial string Note { get; set; } = "";

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnEffectFilterChanged(string value) => Refresh();

    private MadeItem MadeRow(PlayerMadeItem item)
    {
        var effects = string.Join("; ", item.Effects.Select(Formats.MadeEffect));
        return new MadeItem(effects, held.TryGetValue(item.Id, out var n) ? $"{item.Id} · {Formats.Number(n)} held" : item.Id);
    }

    private void Refresh()
    {
        // A combo box clearing its selection gives null: treat it as no filter.
        var effect = EffectFilter is null || EffectFilter == AnyEffect ? null : EffectFilter;
        var q = Search.Trim();
        var rows = ingredients
            .Where(i => q.Length == 0 || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Where(i => effect is null || i.Effects.Any(e => e.Name == effect))
            .Select(i => new IngredientRow(
                i.Name,
                held.TryGetValue(i.Id, out var n) ? Formats.Number(n) : "",
                [.. i.Effects.Select(e => new EffectChip(e.Name, e.Known, e.Name == effect))],
                i.Id,
                Formats.HasNoName(i.Name)))
            .OrderBy(r => r.Unnamed).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Formats.Replace(Rows, rows);
        Note = $"{rows.Count} shown";
    }
}

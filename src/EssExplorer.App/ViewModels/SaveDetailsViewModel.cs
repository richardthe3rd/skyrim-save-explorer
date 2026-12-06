using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EssExplorer.Core.Explorer;
using EssExplorer.Core.GameData;

namespace EssExplorer.App.ViewModels;

/// <summary>What an empty page or list says instead of nothing: why it is empty, and what to do about it if anything.</summary>
public sealed record EmptyState(string Title, string Text)
{
    /// <summary>A search found nothing.</summary>
    public static EmptyState NoMatch(string search) => new("No matches", $"Nothing matches \u201c{search}\u201d.");
}

/// <summary>A label and its value; <see cref="Inferred"/> shows the inferred mark after the label.</summary>
public sealed record LabelValue(string Label, string Value, bool Inferred = false);

/// <summary>One category of the game's statistics, as the game's own menu groups them.</summary>
public sealed record StatGroup(string Title, IReadOnlyList<LabelValue> Rows);

public sealed record Meter(string Name, double Current, double Maximum, string Text)
{
    /// <summary>Health, Magicka and Stamina are drawn in the game's red, blue and green.</summary>
    public bool IsHealth => Name == "Health";

    public bool IsMagicka => Name == "Magicka";

    public bool IsStamina => Name == "Stamina";
}

/// <summary>A name in a list; <see cref="Inferred"/> shows the inferred mark after it.</summary>
public sealed record Chip(string Text, bool Unnamed, bool Inferred = false);

/// <summary>
/// A list of names shown as chips: named entries first (in save order), and form IDs with no name
/// folded into <see cref="Unnamed"/> so they do not crowd out the rest.
/// </summary>
public sealed record ChipGroup(IReadOnlyList<Chip> Named, IReadOnlyList<Chip> Unnamed)
{
    public static ChipGroup From(IEnumerable<string>? list)
    {
        var chips = (list ?? []).Select(s => new Chip(s, Formats.HasNoName(s))).ToList();
        return new ChipGroup([.. chips.Where(c => !c.Unnamed)], [.. chips.Where(c => c.Unnamed)]);
    }

    public bool HasAny => Named.Count + Unnamed.Count > 0;

    public bool HasUnnamed => Unnamed.Count > 0;

    public string UnnamedLabel => $"{Unnamed.Count} without a name";
}

public sealed record SkillRow(string Name, long Base, string Text);

public sealed record InventoryRow(string Item, long Count, bool Worn, string Owner, string FormId, bool Unnamed)
{
    /// <summary>The owner is a form ID with no name: shown like other unnamed IDs.</summary>
    public bool OwnerUnnamed => Formats.HasNoName(Owner);

    /// <summary>The game's inventory group, base value and weight of one item; null if the game's files were not read for it.</summary>
    public ItemInfo? Info { get; init; }

    public string WeightText => Info?.Weight is { } w ? w.ToString("0.##", CultureInfo.CurrentCulture) : "";

    public string ValueText => Info?.Value is { } v ? v.ToString("N0", CultureInfo.CurrentCulture) : "";
}

/// <summary>The player's own potions and poisons, which the save lists (see <see cref="ExplorerRecord.PlayerMade"/>): Potions, as in the game.</summary>
internal sealed class MadeItems(ExplorerRecord record) : IItemInfo
{
    private readonly HashSet<uint> potions = [.. new[] { "potion", "poison" }
        .SelectMany(k => record.PlayerMade.GetValueOrDefault(k) ?? [])
        .Select(i => uint.Parse(i.Id, NumberStyles.HexNumber, CultureInfo.InvariantCulture))];

    public ItemInfo? Item(uint formId) => potions.Contains(formId) ? new ItemInfo(ItemGroup.Potions, null, null) : null;
}

/// <summary>A group heading in the inventory, as the game groups it: its name, items and total weight.</summary>
public sealed record InventoryGroupRow(string Title, string Note);

public sealed record QuestRow(string Name, string State, string HighestStage, string StagesDone, string FormId, int Order)
{
    /// <summary>One line per objective the save records: its text (or index) and inferred state.</summary>
    public string Objectives { get; init; } = "";

    public bool HasObjectives => Objectives.Length > 0;

    /// <summary>The furthest stage as a number, for sorting; -1 when none is done.</summary>
    public long StageMaxValue { get; init; } = -1;

    /// <summary>The stages done, for sorting.</summary>
    public int StagesDoneCount { get; init; }
}

public sealed record Owner(string Key, string Name);

/// <summary>What the details pane shows for one save, built from the explorer record.</summary>
public sealed partial class SaveDetailsViewModel : ObservableObject
{
    public const string PlayerKey = "player";

    private readonly ExplorerRecord record;
    private readonly List<QuestRow> allQuests;
    private readonly LayeredItemInfo items;
    private readonly List<(string Group, LabelValue Row)> allStats;

    /// <param name="record">The explorer record (<see cref="ExplorerData"/>).</param>
    /// <param name="path">The save file.</param>
    /// <param name="names">Names for follower references; none if null.</param>
    /// <param name="objectives">Quest objective text from the game's plugins; objectives are shown by index if null.</param>
    /// <param name="items">Item groups, values and weights from the game's files; none if null.</param>
    public SaveDetailsViewModel(ExplorerRecord record, string path, IFormNames? names = null, IQuestObjectives? objectives = null, IItemInfo? items = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        names ??= NoGameData.Instance;
        // The player's own potions and poisons are created forms (FF...), in no plugin: the save lists them.
        this.items = new LayeredItemInfo(new MadeItems(record), items ?? NoGameData.Instance);
        this.record = record;
        Path = path;
        var h = record.Header;
        Name = h.Name;
        Level = h.Level;
        Race = h.Race.EndsWith("Race", StringComparison.Ordinal) ? h.Race[..^4] : h.Race;
        Location = h.Location;
        PlayTime = Formats.PlayTime(h.Playtime);
        Experience = new Meter("Level progress", h.Xp, h.XpNeeded, $"{h.Xp:0} / {h.XpNeeded:0} XP");
        PlayerStateError = record.PlayerStateError;

        Facts = [.. BuildFacts(record)];
        Attributes = [.. BuildAttributes(record.Player)];
        Skills = [.. BuildSkills(record.Player)];
        Perks = ChipGroup.From(record.Player?.Perks);
        Spells = ChipGroup.From(record.Player?.Spells);
        Favourites = ChipGroup.From(record.Favourites);

        InventoryItemColumn = new SortColumn("Item", false, OnInventorySort);
        InventoryCountColumn = new SortColumn("Count", true, OnInventorySort);
        InventoryOwnerColumn = new SortColumn("Owner", false, OnInventorySort);
        InventoryFormIdColumn = new SortColumn("Form ID", false, OnInventorySort);
        InventoryWeightColumn = new SortColumn("Weight", true, OnInventorySort);
        InventoryValueColumn = new SortColumn("Value", true, OnInventorySort);
        QuestNameColumn = new SortColumn("Quest", false, OnQuestSort);
        QuestStateColumn = new SortColumn("State", false, OnQuestSort);
        QuestStageColumn = new SortColumn("Furthest stage", true, OnQuestSort);
        QuestStagesDoneColumn = new SortColumn("Stages done", true, OnQuestSort);
        QuestFormIdColumn = new SortColumn("Form ID", false, OnQuestSort);
        Owners = [new Owner(PlayerKey, Name), .. Followers().Select(k => new Owner(k, FollowerName(names, k)))];
        SelectedOwner = Owners[0];
        allQuests = [.. BuildQuests(record.Quests, objectives)];
        allStats = [.. record.Stats.Select(kv => (StatCategory(record.StatCategories.GetValueOrDefault(kv.Key, -1)), new LabelValue(kv.Key, Formats.Number(kv.Value))))];
        RefreshQuests();
        RefreshStats();
        Alchemy = new AlchemyViewModel(record, Name);
        Books = new BooksViewModel(record);
    }

    public string Path { get; }

    public AlchemyViewModel Alchemy { get; }

    public BooksViewModel Books { get; }

    /// <summary>The World tab, built on first use so that it can link to <see cref="Map"/>, which is set after construction.</summary>
    public WorldViewModel World => field ??= new WorldViewModel(record, Map);

    /// <summary>The character's Timeline, shared by all its saves; set by the main window.</summary>
    public TimelineViewModel Timeline { get; init; } = new([], (_, _) => throw new InvalidOperationException("no saves"));

    /// <summary>The Map tab; set by the main window, which owns the shared map picture.</summary>
    public MapViewModel? Map { get; init; }

    /// <summary>Set by the main window once the character's earlier save has been read.</summary>
    [ObservableProperty]
    public partial ChangesViewModel Changes { get; set; } = ChangesViewModel.NoPrevious();

    public string Name { get; }

    public long Level { get; }

    public string Race { get; }

    public string Location { get; }

    public string PlayTime { get; }

    public string Title => $"{Name}, level {Level} {Race}";

    public Meter Experience { get; }

    /// <summary>Set when the player's perks, spells and skills could not be read (inferred layout).</summary>
    public string? PlayerStateError { get; }

    public bool HasPlayerStateError => PlayerStateError is not null;

    public IReadOnlyList<LabelValue> Facts { get; }

    public IReadOnlyList<Meter> Attributes { get; }

    public IReadOnlyList<SkillRow> Skills { get; }

    public bool HasAttributes => Attributes.Count > 0;

    public bool HasSkills => Skills.Count > 0;

    public ChipGroup Perks { get; }

    public ChipGroup Spells { get; }

    public ChipGroup Favourites { get; }

    public static string PerksHelp =>
        "Entries without a name are form IDs the game's plugins do not name (without a Data folder, every " +
        "entry the app's own short perk list does not cover), or editor IDs " +
        "of perks the plugins hold without a name. Most are hidden system perks rather than skill perks. The " +
        "perk list's position in the save is inferred, not documented.";

    public static string SkillsHelp =>
        "Base level. A figure in brackets is the current value including temporary bonuses. Read from an " +
        "inferred part of the save.";

    public static string InventoryHelp =>
        "Grouped as the game groups them. Within a group, worn items first (marked with a dot), then named items, then form IDs without " +
        "a name (mostly Creation Club items). Weight and value are each item's base figures from the game's files, " +
        "so they need the game's Data folder; an enchanted item or a filled soul gem is worth more in the game, and a " +
        "potion whose value the game works out from its effects has none shown. " +
        "An owner means the item still belongs to someone else, which is how the game marks stolen goods. " +
        "Followers only store items that differ from their default gear.";

    public static string QuestHelp =>
        "Running and completed are read from flag bits: inferred, not documented. Journal keeps named quests " +
        "that are completed, or running and carrying flag 0x2000 (a guess). Stage numbers are the quest's " +
        "internal stages. Objectives are listed under each quest: the save stores only their numbers and a " +
        "state (current, done, hidden or failed, inferred), and the text comes from the game's files when the Data folder is known.";

    public IReadOnlyList<Owner> Owners { get; }

    public ObservableCollection<InventoryRow> Inventory { get; } = [];

    public SortColumn InventoryItemColumn { get; }

    public SortColumn InventoryCountColumn { get; }

    public SortColumn InventoryOwnerColumn { get; }

    public SortColumn InventoryFormIdColumn { get; }

    public SortColumn InventoryWeightColumn { get; }

    public SortColumn InventoryValueColumn { get; }

    /// <summary>The inventory as shown: a heading for each of the game's groups, then its items.</summary>
    public ObservableCollection<object> InventoryView { get; } = [];

    public SortColumn QuestNameColumn { get; }

    public SortColumn QuestStateColumn { get; }

    public SortColumn QuestStageColumn { get; }

    public SortColumn QuestStagesDoneColumn { get; }

    public SortColumn QuestFormIdColumn { get; }

    private SortColumn[] QuestColumns => [QuestNameColumn, QuestStateColumn, QuestStageColumn, QuestStagesDoneColumn, QuestFormIdColumn];

    private void OnQuestSort(SortColumn column)
    {
        SortColumn.Step(column, QuestColumns);
        RefreshQuests();
    }

    private static int StateOrder(string s) => s switch { "running" => 0, "completed" => 1, "failed" => 2, _ => 3 };

    /// <summary>By the column the user chose, then by name; with none chosen, running first, then completed, then by name.</summary>
    private List<QuestRow> SortQuests(IEnumerable<QuestRow> rows)
    {
        var byName = StringComparer.CurrentCultureIgnoreCase;
        var column = QuestColumns.FirstOrDefault(c => c.Ascending is not null);
        if (column is null)
        {
            return [.. rows.OrderBy(x => StateOrder(x.State)).ThenBy(x => x.Name, byName)];
        }

        Func<QuestRow, double>? number = column == QuestStateColumn ? x => StateOrder(x.State)
            : column == QuestStageColumn ? x => x.StageMaxValue
            : column == QuestStagesDoneColumn ? x => x.StagesDoneCount
            : null;
        Func<QuestRow, string> text = column == QuestFormIdColumn ? x => x.FormId : x => x.Name;
        var sorted = number is not null
            ? (column.IsDescending ? rows.OrderByDescending(number) : rows.OrderBy(number))
            : (column.IsDescending ? rows.OrderByDescending(text, byName) : rows.OrderBy(text, byName));
        return [.. sorted.ThenBy(x => x.Name, byName)];
    }

    private SortColumn[] InventoryColumns =>
        [InventoryItemColumn, InventoryCountColumn, InventoryWeightColumn, InventoryValueColumn, InventoryOwnerColumn, InventoryFormIdColumn];

    public ObservableCollection<QuestRow> Quests { get; } = [];

    /// <summary>Statistics in the game's categories, in the game's order; empty categories are left out.</summary>
    public ObservableCollection<StatGroup> Stats { get; } = [];

    public static IReadOnlyList<string> QuestFilters { get; } =
        ["Journal: active and completed", "Running", "Completed", "Everything in the save"];

    /// <summary>Whose inventory is shown. Null (a combo box clearing its selection) means the player.</summary>
    [ObservableProperty]
    public partial Owner? SelectedOwner { get; set; }

    [ObservableProperty]
    public partial string InventorySearch { get; set; } = "";

    [ObservableProperty]
    public partial string InventoryNote { get; set; } = "";

    [ObservableProperty]
    public partial string QuestSearch { get; set; } = "";

    [ObservableProperty]
    public partial string QuestFilter { get; set; } = QuestFilters[0];

    [ObservableProperty]
    public partial string QuestNote { get; set; } = "";

    [ObservableProperty]
    public partial string StatSearch { get; set; } = "";

    /// <summary>Why the inventory list shows nothing; null when it shows something.</summary>
    [ObservableProperty]
    public partial EmptyState? InventoryEmpty { get; private set; }

    /// <summary>Why the quest list shows nothing; null when it shows something.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowAllQuests))]
    public partial EmptyState? QuestsEmpty { get; private set; }

    /// <summary>The journal is empty only because no quest has a name: offer every quest record instead.</summary>
    public bool CanShowAllQuests => QuestsEmpty is not null && QuestFilter == QuestFilters[0] && QuestSearch.Trim().Length == 0 && allQuests.Count > 0;

    [RelayCommand]
    private void ShowAllQuests() => QuestFilter = QuestFilters[^1];

    /// <summary>Why the statistics show nothing; null when they show something.</summary>
    [ObservableProperty]
    public partial EmptyState? StatsEmpty { get; private set; }

    partial void OnSelectedOwnerChanged(Owner? value) => RefreshInventory();

    partial void OnInventorySearchChanged(string value) => RefreshInventory();

    partial void OnQuestSearchChanged(string value) => RefreshQuests();

    partial void OnQuestFilterChanged(string value) => RefreshQuests();

    partial void OnStatSearchChanged(string value) => RefreshStats();

    /// <summary>A follower's display name: its reference's name in the tables, else "Actor" and the ID.</summary>
    private static string FollowerName(IFormNames names, string key) =>
        uint.TryParse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) && names.Name(id) is { } n
            ? n
            : "Actor " + key;

    private List<string> Followers() => [.. record.FollowerQuestActors.Keys];

    private static IEnumerable<LabelValue> BuildFacts(ExplorerRecord record)
    {
        var h = record.Header;
        yield return new LabelValue("Race", h.Race.EndsWith("Race", StringComparison.Ordinal) ? h.Race[..^4] : h.Race);
        yield return new LabelValue("Location", h.Location);
        yield return new LabelValue("Play time", Formats.PlayTime(h.Playtime));
        if (record.GameTime is { } g)
        {
            yield return new LabelValue("In-game date", $"{g.Day} {g.Month} {g.Year}, {g.Time}");
        }

        yield return new LabelValue("Saved", Formats.SavedAt(h.SavedUtc));
        yield return new LabelValue("Dragon souls unspent", Formats.Number(record.DragonSoulsUnspentDerived));
        if (record.SurvivalNeedsInferred.Count > 0)
        {
            yield return new LabelValue(
                "Survival",
                string.Join(", ", record.SurvivalNeedsInferred.Select(kv => $"{kv.Key} {Formats.Number(kv.Value)}")),
                Inferred: true);
        }
    }

    private static IEnumerable<Meter> BuildAttributes(PlayerState? player)
    {
        if (player is null)
        {
            yield break;
        }

        foreach (var name in new[] { "Health", "Magicka", "Stamina" })
        {
            if (player.AttributesCurrent.TryGetValue(name, out var c) && player.AttributesMaximum.TryGetValue(name, out var m))
            {
                yield return new Meter(name, c, m, $"{Math.Round(c):0} / {Math.Round(m):0}");
            }
        }
    }

    private static IEnumerable<SkillRow> BuildSkills(PlayerState? player)
    {
        if (player is null)
        {
            yield break;
        }

        foreach (var (name, b) in player.SkillsBase.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            yield return new SkillRow(name, b, player.SkillsCurrent.TryGetValue(name, out var n) && n != b ? $"{b} ({n} now)" : $"{b}");
        }
    }

    private void OnInventorySort(SortColumn column)
    {
        SortColumn.Step(column, InventoryColumns);
        RefreshInventory();
    }

    /// <summary>By the column the user chose, then by name; with none chosen, worn first, then named, then by name.</summary>
    private List<InventoryRow> SortInventory(List<InventoryRow> rows)
    {
        var byName = StringComparer.CurrentCultureIgnoreCase;
        var column = InventoryColumns.FirstOrDefault(c => c.Ascending is not null);
        if (column is null)
        {
            return [.. rows.OrderByDescending(x => x.Worn).ThenBy(x => x.Unnamed).ThenBy(x => x.Item, byName)];
        }

        Func<InventoryRow, string> text = column == InventoryOwnerColumn ? x => x.Owner
            : column == InventoryFormIdColumn ? x => x.FormId
            : x => x.Item;
        Func<InventoryRow, double>? number = column == InventoryCountColumn ? x => x.Count
            : column == InventoryWeightColumn ? x => x.Info?.Weight ?? -1
            : column == InventoryValueColumn ? x => x.Info?.Value is { } v ? v : -1
            : null;
        var sorted = number is not null
            ? (column.IsDescending ? rows.OrderByDescending(number) : rows.OrderBy(number))
            : (column.IsDescending ? rows.OrderByDescending(text, byName) : rows.OrderBy(text, byName));
        return [.. sorted.ThenBy(x => x.Item, byName)];
    }

    private ItemInfo? ItemOf(string formId) =>
        uint.TryParse(formId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) ? items.Item(id) : null;

    /// <summary>A group's heading: the game's name for it, and its items and total weight where every weight is known.</summary>
    private static InventoryGroupRow GroupRow(ItemGroup? group, List<InventoryRow> rows)
    {
        var title = group?.ToString() ?? "Not known";
        var count = rows.Count == 1 ? "1 item" : $"{rows.Count} items";
        return rows.All(r => r.Info?.Weight is not null)
            ? new InventoryGroupRow(title, $"{count}, weight {rows.Sum(r => r.Count * (double)r.Info!.Value.Weight!.Value).ToString("0.#", CultureInfo.CurrentCulture)}")
            : new InventoryGroupRow(title, count);
    }

    private void RefreshInventory()
    {
        var owner = SelectedOwner?.Key ?? PlayerKey;
        var list = owner == PlayerKey ? record.Inventory : record.FollowerQuestActors.GetValueOrDefault(owner);
        var stacks = (list ?? [])
            .Select(x => new InventoryRow(x.Item, x.Count, x.Worn, x.OwnerName ?? "", x.Id, Formats.HasNoName(x.Item)) { Info = ItemOf(x.Id) })
            .Where(x => x.Count > 0)
            .ToList();
        var q = InventorySearch.Trim();
        var rows = stacks
            .Where(x => q.Length == 0 || x.Item.Contains(q, StringComparison.OrdinalIgnoreCase) || x.FormId.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var grouped = SortInventory(rows).GroupBy(x => x.Info?.Group).OrderBy(g => g.Key ?? (ItemGroup)int.MaxValue).ToList();
        Formats.Replace(Inventory, [.. grouped.SelectMany(g => g)]);
        Formats.Replace(InventoryView, [.. grouped.SelectMany(g => g.Cast<object>().Prepend(GroupRow(g.Key, [.. g])))]);
        var owned = stacks.Count(x => x.Owner.Length > 0);
        InventoryNote = $"{rows.Count} of {stacks.Count} items" + (owned > 0 ? $", {owned} owned by someone else" : "");
        InventoryEmpty = rows.Count > 0 ? null
            : q.Length > 0 ? EmptyState.NoMatch(q)
            : new EmptyState("Nothing carried", owner == PlayerKey ? "The save lists no items for the player." : "The save stores no items for this follower.");
    }

    /// <summary>
    /// An objective's state as stored in the save. INFERRED from the test saves: 1 is on running
    /// quests' newest objectives, 3 on finished ones, 4 only on stopped quests; 2 looks like done but
    /// no longer shown. This matches CommonLibSSE's objective states as recalled, not checked.
    /// </summary>
    public static string ObjectiveState(long state) => state switch
    {
        1 => "current",
        2 => "done, hidden",
        3 => "done",
        4 => "failed",
        _ => string.Create(CultureInfo.InvariantCulture, $"state {state}"),
    };

    private static string DescribeObjectives(uint questId, IReadOnlyList<QuestObjectiveState> stored, IQuestObjectives? texts) =>
        string.Join('\n', stored.Select(o =>
        {
            var text = texts?.Objective(questId, (int)o.Index) ?? string.Create(CultureInfo.InvariantCulture, $"Objective {o.Index}");
            return $"{text} ({ObjectiveState(o.State)})";
        }));

    private static IEnumerable<QuestRow> BuildQuests(IReadOnlyList<QuestState> quests, IQuestObjectives? objectives)
    {
        foreach (var q in quests)
        {
            var flags = int.Parse(q.Flags, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var journal = Formats.IsNamedQuest(q.Name) && (q.State == "completed" || (q.State == "running" && (flags & 0x2000) != 0));
            yield return new QuestRow(
                q.Name,
                q.State,
                q.StageMax is { } max ? Formats.Number(max) : "",
                $"{q.StagesDone.Count} / {q.StagesKnown}",
                q.Id,
                journal ? 1 : 0)
            {
                StageMaxValue = q.StageMax ?? -1,
                StagesDoneCount = q.StagesDone.Count,
                Objectives = DescribeObjectives(uint.Parse(q.Id, NumberStyles.HexNumber, CultureInfo.InvariantCulture), q.ObjectivesInferred, objectives),
            };
        }
    }

    private void RefreshQuests()
    {
        var q = QuestSearch.Trim();
        var filter = Array.IndexOf([.. QuestFilters], QuestFilter);
        var rows = SortQuests(allQuests
            .Where(x => q.Length == 0 || x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Objectives.Contains(q, StringComparison.OrdinalIgnoreCase) || x.FormId.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Where(x => filter switch
            {
                0 => x.Order == 1,
                1 => x.State == "running",
                2 => x.State == "completed",
                _ => true,
            }));
        Formats.Replace(Quests, rows);
        QuestNote = $"{rows.Count} shown of {allQuests.Count} quest records";
        QuestsEmpty = rows.Count > 0 ? null
            : q.Length > 0 ? EmptyState.NoMatch(q)
            : allQuests.Count == 0 ? new EmptyState("No quests", "The save holds no quest records.")
            : filter == 0 && !allQuests.Any(x => Formats.IsNamedQuest(x.Name))
                ? new EmptyState("The journal needs quest names", "The journal lists quests by their names, which come from the game's Data folder. Without it, every quest record is still in the save, shown by form ID.")
                : new EmptyState("No quests here", $"No quest in the save is {(filter == 1 ? "running" : filter == 2 ? "completed" : "in the journal")}.");
        OnPropertyChanged(nameof(CanShowAllQuests));
    }

    private void RefreshStats()
    {
        var q = StatSearch.Trim();
        Formats.Replace(Stats, allStats
            .Where(s => q.Length == 0 || s.Row.Label.Contains(q, StringComparison.OrdinalIgnoreCase))
            .GroupBy(s => s.Group)
            .OrderBy(g => Array.IndexOf(StatCategories, g.Key) is var i and >= 0 ? i : StatCategories.Length)
            .Select(g => new StatGroup(g.Key, [.. g.Select(s => s.Row)])));
        StatsEmpty = Stats.Count > 0 ? null
            : q.Length > 0 ? EmptyState.NoMatch(q)
            : new EmptyState("No statistics", "Every statistic in the save is zero.");
    }

    /// <summary>The categories of the game's General Stats menu, by the number the save stores (UESP, Misc Stats).
    /// 6 is the DLC stats, which the game keeps but does not show.</summary>
    private static readonly string[] StatCategories = ["General", "Quests", "Combat", "Magic", "Crafting", "Crime", "DLC (not shown in the game)"];

    private static string StatCategory(long category) =>
        category >= 0 && category < StatCategories.Length ? StatCategories[category] : "Other";

}

/// <summary>Display formats shared by the views.</summary>
public static partial class Formats
{
    // 8 hex digits, perhaps with a perk's rank after it ("0401CAEA r2"), as UnresolvedForms reads them.
    [GeneratedRegex(@"^[0-9A-F]{8}( r\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex FormIdPattern();

    [GeneratedRegex(@"^(?<name>.+) mag (?<mag>\S+) dur (?<dur>\d+)s$", RegexOptions.CultureInvariant)]
    private static partial Regex MadeEffectPattern();

    [GeneratedRegex(@"\s", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^(dun|DLC|MS\d|MG\d|DA\d|Dialogue|WI|CW|BYOH|Tutorial|Patch|Achievements|Freeform)", RegexOptions.CultureInvariant)]
    private static partial Regex InternalQuestPrefix();

    /// <summary>What an outlined 8-digit entry means, for the (i) notes.</summary>
    public static string UnnamedHelp =>
        "Outlined entries have no name: an 8-digit form ID that no table or plugin names (the first two digits are " +
        "the plugin's place in the save's load order, listed on the World tab), or a record's editor ID, marked " +
        "\"(editor ID)\", when the game's files hold the record without a name.";

    /// <summary>Replace a shown list's contents.</summary>
    public static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(items);
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    /// <summary>A name that is still a bare form ID (the game's files give it no name), perhaps with a perk's rank.</summary>
    public static bool IsFormId(string s) => FormIdPattern().IsMatch(s);

    /// <summary>
    /// No real name: a bare form ID, or a record's editor ID shown in its place (the record has no
    /// name in the game's files). Both are shown outlined and after the named entries.
    /// </summary>
    public static bool HasNoName(string s) => IsFormId(s) || IsEditorId(s);

    /// <summary>A record's editor ID shown because it has no name (see <see cref="PluginFormNames.IsEditorIdName"/>).</summary>
    public static bool IsEditorId(string s) => PluginFormNames.IsEditorIdName(s);

    /// <summary>The explorer's heuristic for quests a player would recognise: a spaced name, not an editor ID.</summary>
    public static bool IsNamedQuest(string s) => !IsEditorId(s) && Whitespace().IsMatch(s) && !InternalQuestPrefix().IsMatch(s);

    /// <summary>A player-made item's effect, "Resist Fire mag 13 dur 60s", as "Resist Fire 13 for 60 s".</summary>
    public static string MadeEffect(string explorerValue)
    {
        ArgumentNullException.ThrowIfNull(explorerValue);
        var m = MadeEffectPattern().Match(explorerValue);
        if (!m.Success)
        {
            return explorerValue;
        }

        var dur = m.Groups["dur"].Value;
        return $"{m.Groups["name"].Value} {m.Groups["mag"].Value}" + (dur == "0" ? "" : $" for {dur} s");
    }

    /// <summary>The header's play time "hhh.mm.ss" as "18 h 14 min".</summary>
    public static string PlayTime(string headerValue)
    {
        ArgumentNullException.ThrowIfNull(headerValue);
        var parts = headerValue.Split('.');
        return parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            ? $"{h} h {m:00} min"
            : headerValue;
    }

    public static string SavedAt(DateTime utc) =>
        utc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    public static string SavedAt(string pythonUtc) =>
        DateTime.TryParse(pythonUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
            ? SavedAt(t)
            : pythonUtc;

    public static string Number(object? v) => v switch
    {
        long l => l.ToString("N0", CultureInfo.CurrentCulture),
        int i => i.ToString("N0", CultureInfo.CurrentCulture),
        double d when d == Math.Floor(d) => d.ToString("N0", CultureInfo.CurrentCulture),
        double d => d.ToString("0.##", CultureInfo.CurrentCulture),
        null => "",
        _ => Convert.ToString(v, CultureInfo.CurrentCulture) ?? "",
    };
}

namespace EssExplorer.Core.Explorer;

/// <summary>A value that differs between two saves.</summary>
public sealed record Change<T>(string Name, T Before, T After);

/// <summary>A count that differs between two saves, by <see cref="Delta"/> (after minus before).</summary>
public sealed record CountChange(string Name, long Delta);

/// <summary>An item whose total count differs between two saves (form ID <see cref="Id"/>, 8 hex digits).</summary>
public sealed record ItemChange(string Id, string Name, long Delta);

/// <summary>
/// A quest that changed: <see cref="StateBefore"/> null when the earlier save did not hold it. The states and
/// stages are the explorer record's, which reads states from flag bits (inferred).
/// </summary>
public sealed record QuestChange(string Id, string Name, string? StateBefore, string State, long? StageBefore, long? Stage)
{
    /// <summary>The earlier save did not hold the quest.</summary>
    public bool Started => StateBefore is null;
}

/// <summary>Effects of an ingredient that the later save knows and the earlier did not (heuristic reading).</summary>
public sealed record IngredientLearned(string Id, string Name, IReadOnlyList<string> Effects);

/// <summary>Why perks, spells and skills were not compared: the inferred player layout failed in one of the saves.</summary>
public enum PlayerStateMissing
{
    None,
    Current,
    Previous,
}

/// <summary>
/// What differs between a save (<c>current</c>) and an earlier one of the same character (<c>previous</c>),
/// compared on their explorer records. Lists keep the current record's order unless noted.
/// </summary>
public sealed record ExplorerDiff
{
    /// <summary>Null when the level is the same.</summary>
    public Change<long>? Level { get; init; }

    /// <summary>
    /// Perks, spells and skills come from the inferred player layout, which some saves fail; comparing then would
    /// invent changes, so they are left empty and this says which save failed.
    /// </summary>
    public PlayerStateMissing PlayerStateMissing { get; init; }

    /// <summary>Base skill values that changed, for skills both saves hold.</summary>
    public required IReadOnlyList<Change<long>> Skills { get; init; }

    public required IReadOnlyList<string> NewPerks { get; init; }

    public required IReadOnlyList<string> NewSpells { get; init; }

    /// <summary>Statistics that changed; one missing from a save counts as 0.</summary>
    public required IReadOnlyList<CountChange> Stats { get; init; }

    public required IReadOnlyList<string> LocationsCleared { get; init; }

    public required IReadOnlyList<BookRead> BooksRead { get; init; }

    public required IReadOnlyList<QuestChange> Quests { get; init; }

    public required IReadOnlyList<IngredientLearned> IngredientsLearned { get; init; }

    /// <summary>
    /// The player's own items whose total count changed, by form ID (stacks of one item added up); named by the
    /// current save, or the earlier one for an item no longer held. In no particular order.
    /// </summary>
    public required IReadOnlyList<ItemChange> Inventory { get; init; }

    public static ExplorerDiff Compare(ExplorerRecord current, ExplorerRecord previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);
        var h = current.Header;
        var p = previous.Header;
        var missing = current.Player is null ? PlayerStateMissing.Current
            : previous.Player is null ? PlayerStateMissing.Previous
            : PlayerStateMissing.None;
        return new ExplorerDiff
        {
            Level = h.Level != p.Level ? new Change<long>("Level", p.Level, h.Level) : null,
            PlayerStateMissing = missing,
            Skills = current.Player is { } now && previous.Player is { } before
                ? [.. now.SkillsBase
                    .Where(s => before.SkillsBase.TryGetValue(s.Key, out var old) && old != s.Value)
                    .Select(s => new Change<long>(s.Key, before.SkillsBase[s.Key], s.Value))]
                : [],
            NewPerks = missing == PlayerStateMissing.None ? Added(current.Player!.Perks, previous.Player!.Perks) : [],
            NewSpells = missing == PlayerStateMissing.None ? Added(current.Player!.Spells, previous.Player!.Spells) : [],
            Stats = [.. current.Stats.Keys.Union(previous.Stats.Keys, StringComparer.Ordinal)
                .Select(k => new CountChange(k, current.Stats.GetValueOrDefault(k) - previous.Stats.GetValueOrDefault(k)))
                .Where(c => c.Delta != 0)],
            LocationsCleared = Added(current.LocationsCleared, previous.LocationsCleared),
            BooksRead = BooksAdded(current, previous),
            Quests = QuestChanges(current, previous),
            IngredientsLearned = IngredientChanges(current, previous),
            Inventory = InventoryChanges(current, previous),
        };
    }

    private static List<BookRead> BooksAdded(ExplorerRecord current, ExplorerRecord previous)
    {
        var before = previous.BooksRead.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        return [.. current.BooksRead.Where(b => !before.Contains(b.Id))];
    }

    private static List<string> Added(IReadOnlyList<string> current, IReadOnlyList<string> previous)
    {
        var before = previous.ToHashSet(StringComparer.Ordinal);
        return [.. current.Where(s => !before.Contains(s))];
    }

    // A quest the earlier save did not hold counts as started only once it has a stage.
    private static List<QuestChange> QuestChanges(ExplorerRecord current, ExplorerRecord previous)
    {
        // A damaged save may list one form twice: the first entry counts, rather than the comparison failing.
        var before = new Dictionary<string, QuestState>(StringComparer.Ordinal);
        foreach (var q in previous.Quests)
        {
            before.TryAdd(q.Id, q);
        }

        var changes = new List<QuestChange>();
        foreach (var q in current.Quests)
        {
            if (!before.TryGetValue(q.Id, out var o))
            {
                if (q.StageMax is not null)
                {
                    changes.Add(new QuestChange(q.Id, q.Name, null, q.State, null, q.StageMax));
                }
            }
            else if (o.State != q.State || o.StageMax != q.StageMax)
            {
                changes.Add(new QuestChange(q.Id, q.Name, o.State, q.State, o.StageMax, q.StageMax));
            }
        }

        return changes;
    }

    private static List<IngredientLearned> IngredientChanges(ExplorerRecord current, ExplorerRecord previous)
    {
        var before = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var i in previous.IngredientsKnown)
        {
            before.TryAdd(i.Id, i.Mask);
        }

        var learned = new List<IngredientLearned>();
        foreach (var i in current.IngredientsKnown)
        {
            var old = before.GetValueOrDefault(i.Id);
            var effects = i.Effects.Where((e, k) => e.Known && (old >> k & 1) == 0).Select(e => e.Name).ToList();
            if (effects.Count > 0)
            {
                learned.Add(new IngredientLearned(i.Id, i.Name, effects));
            }
        }

        return learned;
    }

    private static List<ItemChange> InventoryChanges(ExplorerRecord current, ExplorerRecord previous)
    {
        static Dictionary<string, (string Item, long Count)> Totals(ExplorerRecord r)
        {
            var totals = new Dictionary<string, (string Item, long Count)>(StringComparer.Ordinal);
            foreach (var x in r.Inventory.Where(x => x.Count > 0))
            {
                totals[x.Id] = (x.Item, totals.GetValueOrDefault(x.Id).Count + x.Count);
            }

            return totals;
        }

        var now = Totals(current);
        var before = Totals(previous);
        return [.. now.Keys.Union(before.Keys, StringComparer.Ordinal)
            .Select(id => new ItemChange(
                id,
                now.TryGetValue(id, out var a) ? a.Item : before[id].Item,
                now.GetValueOrDefault(id).Count - before.GetValueOrDefault(id).Count))
            .Where(c => c.Delta != 0)];
    }
}

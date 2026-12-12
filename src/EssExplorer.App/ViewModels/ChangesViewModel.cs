using System.Globalization;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

/// <summary>One line of a change list. <paramref name="Up"/>: a gain (null when neither).</summary>
public sealed record ChangeRow(string Label, string Value, bool? Up)
{
    public bool IsUp => Up is true;

    public bool IsDown => Up is false;
}

/// <summary>One card of changes. <c>Unavailable</c> says why the block could not be compared; null when it was.</summary>
public sealed record ChangeBlock(string Title, IReadOnlyList<ChangeRow> Rows, string? Unavailable = null)
{
    /// <summary>The block's values are inferred: the title carries the inferred mark.</summary>
    public bool Inferred { get; init; }

    public bool HasRows => Rows.Count > 0;

    /// <summary>"No change.", or why there is nothing to compare.</summary>
    public string EmptyText => Unavailable ?? "No change.";
}

/// <summary>
/// The Changes tab: what differs between a save and the one the same character made before it,
/// compared on the explorer records (as the HTML explorer's Changes tab does).
/// </summary>
public sealed class ChangesViewModel
{
    private ChangesViewModel(string heading, string note, IReadOnlyList<ChangeBlock> blocks)
    {
        Heading = heading;
        Note = note;
        Blocks = blocks;
    }

    public string Heading { get; }

    public string Note { get; }

    /// <summary>Nothing was compared (no earlier save, still reading, or it failed): the note is the whole page.</summary>
    public EmptyState? Empty => Blocks.Count > 0 ? null : new EmptyState(Note.StartsWith("Reading", StringComparison.Ordinal) ? "Comparing…" : "Nothing to compare", Note);

    public IReadOnlyList<ChangeBlock> Blocks { get; }

    public static string Help =>
        "Compared with the save this character made just before it (by the time in the save's header). " +
        "Quest states are read from flag bits (inferred); only quests with a player-facing name are listed. " +
        "Ingredient effects come from a heuristic reading. Inventory is the player's own.";

    /// <summary>Shown while the earlier save is being read.</summary>
    public static ChangesViewModel Reading(string previousTitle) =>
        new("Changes", $"Reading {previousTitle} to compare…", []);

    /// <summary>No earlier save of this character to compare with.</summary>
    public static ChangesViewModel NoPrevious(string? reason = null) =>
        new("Changes", reason ?? "This is the character's oldest save in the folder, so there is nothing to compare it with.", []);

    public static ChangesViewModel Failed(string previousTitle, string message) =>
        new("Changes", $"{previousTitle} could not be read, so there is nothing to compare with: {message}", []);

    /// <summary>Compare <paramref name="current"/> with <paramref name="previous"/> (explorer records).</summary>
    public static ChangesViewModel Compare(ExplorerRecord current, ExplorerRecord previous, string previousTitle)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);
        var ph = previous.Header;
        var note = $"{previousTitle} was made at {ph.Location}, {Formats.PlayTime(ph.Played, ph.Playtime)} into the game.";
        return new($"Changes since {previousTitle}", note,
        [
            new("Character", [.. Character(current, previous)]),
            PlayerState(current, previous) is { } missing
                ? new("Perks and spells", [], missing)
                : new("Perks and spells", [.. Added(current.Player!.Perks, previous.Player!.Perks, "perk"), .. Added(current.Player.Spells, previous.Player.Spells, "spell")]),
            new("Statistics", [.. Stats(current, previous)]),
            new("Places and books", [.. Places(current, previous), .. Books(current, previous)]),
            new("Quests", [.. Quests(current, previous)]) { Inferred = true },
            new("Ingredient effects learned", [.. Ingredients(current, previous)]),
            new($"Inventory ({current.Header.Name})", [.. Inventory(current, previous)]),
        ]);
    }

    /// <summary>
    /// Perks, spells and skills come from the inferred player layout, which some saves fail; the explorer
    /// record then leaves them out (and says why in PlayerStateError), so comparing would invent changes.
    /// </summary>
    private static string? PlayerState(ExplorerRecord current, ExplorerRecord previous) =>
        current.Player is null ? "Not compared: this save's perks and spells could not be read."
        : previous.Player is null ? "Not compared: the earlier save's perks and spells could not be read."
        : null;

    private static string Signed(long n) => (n > 0 ? "+" : "") + n.ToString("N0", CultureInfo.CurrentCulture);

    private static IEnumerable<ChangeRow> Character(ExplorerRecord current, ExplorerRecord previous)
    {
        var h = current.Header;
        var p = previous.Header;
        if (h.Level != p.Level)
        {
            yield return new("Level", $"{p.Level} → {h.Level}", h.Level > p.Level);
        }

        yield return new("Time played", $"{Formats.PlayTime(p.Played, p.Playtime)} → {Formats.PlayTime(h.Played, h.Playtime)}", null);
        if (current.Player is { } now && previous.Player is { } before)
        {
            foreach (var (skill, v) in now.SkillsBase)
            {
                if (before.SkillsBase.TryGetValue(skill, out var old) && v != old)
                {
                    yield return new(skill, $"{old} → {v}", v > old);
                }
            }
        }
    }

    private static IEnumerable<ChangeRow> Added(IReadOnlyList<string> current, IReadOnlyList<string> previous, string what)
    {
        var before = previous.ToHashSet(StringComparer.Ordinal);
        return current.Where(s => !before.Contains(s)).Select(s => new ChangeRow(s, "new " + what, true));
    }

    private static IEnumerable<ChangeRow> Stats(ExplorerRecord current, ExplorerRecord previous)
    {
        foreach (var key in current.Stats.Keys.Union(previous.Stats.Keys, StringComparer.Ordinal))
        {
            var n = current.Stats.GetValueOrDefault(key) - previous.Stats.GetValueOrDefault(key);
            if (n != 0)
            {
                yield return new(key, Signed(n), n > 0);
            }
        }
    }

    private static IEnumerable<ChangeRow> Places(ExplorerRecord current, ExplorerRecord previous)
    {
        var before = previous.LocationsCleared.ToHashSet(StringComparer.Ordinal);
        return current.LocationsCleared.Where(l => !before.Contains(l)).Select(l => new ChangeRow(l, "cleared", true));
    }

    private static IEnumerable<ChangeRow> Books(ExplorerRecord current, ExplorerRecord previous)
    {
        var before = previous.BooksRead.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        return current.BooksRead
            .Where(b => !before.Contains(b.Id))
            .Select(b => new ChangeRow(b.Name, b.SkillBook ? "skill book read" : "read", null));
    }

    private static IEnumerable<ChangeRow> Quests(ExplorerRecord current, ExplorerRecord previous)
    {
        var before = previous.Quests.ToDictionary(q => q.Id, StringComparer.Ordinal);
        foreach (var q in current.Quests)
        {
            if (!Formats.IsNamedQuest(q.Name))
            {
                continue;
            }

            if (!before.TryGetValue(q.Id, out var o))
            {
                if (q.StageMax is { } s)
                {
                    yield return new(q.Name, $"started, stage {s}", null);
                }

                continue;
            }

            if (o.State != q.State)
            {
                yield return new(q.Name, $"{o.State} → {q.State}", q.State == "completed" ? true : null);
            }
            else if (o.StageMax != q.StageMax)
            {
                yield return new(q.Name, $"stage {o.StageMax?.ToString(CultureInfo.CurrentCulture) ?? "–"} → {q.StageMax}", null);
            }
        }
    }

    private static IEnumerable<ChangeRow> Ingredients(ExplorerRecord current, ExplorerRecord previous)
    {
        var before = previous.IngredientsKnown.ToDictionary(i => i.Id, i => i.Mask, StringComparer.Ordinal);
        foreach (var i in current.IngredientsKnown)
        {
            var old = before.GetValueOrDefault(i.Id);
            var learned = i.Effects
                .Where((e, k) => e.Known && (old >> k & 1) == 0)
                .Select(e => e.Name)
                .ToList();
            if (learned.Count > 0)
            {
                yield return new(i.Name, string.Join(", ", learned), true);
            }
        }
    }

    private static IEnumerable<ChangeRow> Inventory(ExplorerRecord current, ExplorerRecord previous)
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
        return now.Keys.Union(before.Keys, StringComparer.Ordinal)
            .Select(id => (Item: now.TryGetValue(id, out var a) ? a.Item : before[id].Item,
                           Delta: now.GetValueOrDefault(id).Count - before.GetValueOrDefault(id).Count))
            .Where(x => x.Delta != 0)
            .OrderBy(x => Formats.HasNoName(x.Item)).ThenBy(x => x.Item, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new ChangeRow(x.Item, Signed(x.Delta), x.Delta > 0));
    }
}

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
        var diff = ExplorerDiff.Compare(current, previous);
        return new($"Changes since {previousTitle}", note,
        [
            new("Character", [.. Character(diff, current, previous)]),
            diff.PlayerStateMissing switch
            {
                PlayerStateMissing.Current => new("Perks and spells", [], "Not compared: this save's perks and spells could not be read."),
                PlayerStateMissing.Previous => new("Perks and spells", [], "Not compared: the earlier save's perks and spells could not be read."),
                _ => new("Perks and spells", [.. diff.NewPerks.Select(s => new ChangeRow(s, "new perk", true)), .. diff.NewSpells.Select(s => new ChangeRow(s, "new spell", true))]),
            },
            new("Statistics", [.. diff.Stats.Select(c => new ChangeRow(c.Name, Signed(c.Delta), c.Delta > 0))]),
            new("Places and books",
            [
                .. diff.LocationsCleared.Select(l => new ChangeRow(l, "cleared", true)),
                .. diff.BooksRead.Select(b => new ChangeRow(b.Name, b.SkillBook ? "skill book read" : "read", null)),
            ]),
            new("Quests", [.. diff.Quests.Where(q => ShownNames.IsPlayerFacingQuest(q.Name)).Select(Quest)]) { Inferred = true },
            new("Ingredient effects learned", [.. diff.IngredientsLearned.Select(i => new ChangeRow(i.Name, string.Join(", ", i.Effects), true))]),
            new($"Inventory ({current.Header.Name})",
            [
                .. diff.Inventory
                    .OrderBy(c => ShownNames.HasNoName(c.Name)).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(c => new ChangeRow(c.Name, Signed(c.Delta), c.Delta > 0)),
            ]),
        ]);
    }

    private static string Signed(long n) => (n > 0 ? "+" : "") + n.ToString("N0", CultureInfo.CurrentCulture);

    private static IEnumerable<ChangeRow> Character(ExplorerDiff diff, ExplorerRecord current, ExplorerRecord previous)
    {
        if (diff.Level is { } level)
        {
            yield return new("Level", $"{level.Before} → {level.After}", level.After > level.Before);
        }

        var (h, p) = (current.Header, previous.Header);
        yield return new("Time played", $"{Formats.PlayTime(p.Played, p.Playtime)} → {Formats.PlayTime(h.Played, h.Playtime)}", null);
        foreach (var s in diff.Skills)
        {
            yield return new(s.Name, $"{s.Before} → {s.After}", s.After > s.Before);
        }
    }

    private static ChangeRow Quest(QuestChange q) =>
        q.Started ? new(q.Name, $"started, stage {q.Stage}", null)
        : q.StateBefore != q.State ? new(q.Name, $"{q.StateBefore} → {q.State}", q.State == "completed" ? true : null)
        : new(q.Name, $"stage {q.StageBefore?.ToString(CultureInfo.CurrentCulture) ?? "–"} → {q.Stage}", null);
}

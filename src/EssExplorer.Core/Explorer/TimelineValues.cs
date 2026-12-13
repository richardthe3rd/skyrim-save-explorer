namespace EssExplorer.Core.Explorer;

/// <summary>
/// The numbers one save gives the Timeline, by name, in the order a picker lists them: level, gold
/// carried, the attribute maximums, ingredient effects known, books read, base skills, then the
/// statistics the save holds. A statistic with the same name as an earlier value is left out.
/// </summary>
/// <param name="Values">Every value, by name.</param>
/// <param name="Statistics">
/// Which of <paramref name="Values"/> are statistics. The save leaves out a statistic whose value is 0,
/// so a statistic another save has and this one lacks reads as 0; a missing skill or attribute
/// (the player's inferred layout did not fit) stays missing.
/// </param>
public sealed record TimelineValues(IReadOnlyDictionary<string, double> Values, IReadOnlySet<string> Statistics)
{
    /// <summary>The form ID inventory items carry for gold (a form Skyrim.esm defines at a fixed ID).</summary>
    public const string GoldId = "0000000F";

    public static TimelineValues From(ExplorerRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var values = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Level"] = record.Header.Level,
            ["Gold carried"] = record.Inventory.Where(x => x.Id == GoldId).Sum(x => x.Count),
        };
        if (record.Player is { } player)
        {
            foreach (var (name, v) in player.AttributesMaximum)
            {
                values[$"{name} maximum"] = v;
            }
        }

        values["Ingredient effects known"] = record.IngredientsKnown.Sum(i => i.Effects.Count(e => e.Known));
        values["Books read (records)"] = record.BooksRead.Count;
        if (record.Player is { } p)
        {
            foreach (var (name, v) in p.SkillsBase)
            {
                values[name] = v;
            }
        }

        var statistics = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, v) in record.Stats)
        {
            if (values.TryAdd(name, v))
            {
                statistics.Add(name);
            }
        }

        return new TimelineValues(values, statistics);
    }
}

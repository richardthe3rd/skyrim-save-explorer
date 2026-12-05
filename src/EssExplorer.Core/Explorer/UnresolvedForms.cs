using System.Globalization;
using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.Explorer;

/// <summary>A form ID the explorer record shows without a name, and where in the record it appears.</summary>
/// <param name="FormId">The load-order form ID.</param>
/// <param name="Places">Where it appears, as record paths such as <c>inventory[].item</c>, with a count each.</param>
public sealed record UnresolvedForm(uint FormId, IReadOnlyList<(string Place, int Count)> Places);

/// <summary>
/// Finds the form IDs an explorer record shows in place of a name, for the diagnostics report.
/// </summary>
/// <remarks>
/// Heuristic: <see cref="ExplorerData"/> writes an unnamed form as its 8 hex digits (a perk can carry
/// a rank, <c>0401CAEA r2</c>), so any such text counts, except under keys that always hold a raw
/// form ID next to its name (<see cref="RawIdKeys"/>). A name that happens to be 8 hex digits would be
/// counted too; none is known.
/// </remarks>
public static class UnresolvedForms
{
    /// <summary>Keys whose values are form IDs by design, not names standing in for one.</summary>
    public static IReadOnlySet<string> RawIdKeys { get; } =
        new HashSet<string>(["id", "flags", "owner", "worldspace", "cell", "faction"], StringComparer.Ordinal);

    /// <summary>Every unnamed form ID in <paramref name="explorer"/>, in form ID order.</summary>
    public static IReadOnlyList<UnresolvedForm> Find(Record explorer)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        var found = new SortedDictionary<uint, Dictionary<string, int>>();
        Walk(explorer, "", found);
        return [.. found.Select(f => new UnresolvedForm(f.Key, [.. f.Value.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value))]))];
    }

    private static void Walk(object? value, string path, SortedDictionary<uint, Dictionary<string, int>> found)
    {
        switch (value)
        {
            case Record record:
                foreach (var (key, child) in record)
                {
                    if (!RawIdKeys.Contains(key))
                    {
                        // Keys that are themselves form IDs (follower_quest_actors) are folded into one place.
                        Walk(child, (path.Length == 0 ? "" : path + ".") + (TryParse(key, out _) ? "*" : key), found);
                    }
                }

                break;
            case List<object?> list:
                foreach (var item in list)
                {
                    Walk(item, path + "[]", found);
                }

                break;
            case string text when TryParse(text, out var id):
                var places = found.TryGetValue(id, out var p) ? p : found[id] = new(StringComparer.Ordinal);
                places[path] = places.GetValueOrDefault(path) + 1;
                break;
        }
    }

    private static readonly System.Buffers.SearchValues<char> UpperHex = System.Buffers.SearchValues.Create("0123456789ABCDEF");

    /// <summary>8 hex digits, optionally followed by a perk rank (" r2").</summary>
    private static bool TryParse(string text, out uint id)
    {
        id = 0;
        var hex = text.AsSpan();
        if (hex.Length > 10 && hex[8..10].SequenceEqual(" r") && !hex[10..].ContainsAnyExceptInRange('0', '9'))
        {
            hex = hex[..8];
        }

        return hex.Length == 8 && !hex.ContainsAnyExcept(UpperHex)
            && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out id);
    }

    /// <summary>
    /// Which plugin a load-order form ID belongs to: the top byte indexes the save's plugin list, FE
    /// plus the next 12 bits the light plugin list; FF marks a form the game created in the save.
    /// </summary>
    public static string Owner(uint formId, IReadOnlyList<string> plugins, IReadOnlyList<string> lightPlugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(lightPlugins);
        var top = (int)(formId >> 24);
        if (top == 0xFF)
        {
            return "FF (created in the save, no plugin)";
        }

        if (top == 0xFE)
        {
            var light = (int)((formId >> 12) & 0xFFF);
            return string.Create(CultureInfo.InvariantCulture, $"FE:{light:X3} ") + (light < lightPlugins.Count ? lightPlugins[light] : "(past the end of the light plugin list)");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{top:X2} ") + (top < plugins.Count ? plugins[top] : "(past the end of the plugin list)");
    }
}

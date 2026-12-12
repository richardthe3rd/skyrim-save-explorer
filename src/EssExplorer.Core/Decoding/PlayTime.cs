using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// The header's <see cref="Header.GameDate"/>: the time played, as the game's load menu shows it,
/// "hhh.mm.ss" (for example "018.14.42").
/// </summary>
public static class PlayTime
{
    /// <summary>The time played; null when <paramref name="gameDate"/> is not in the "hhh.mm.ss" form.</summary>
    public static TimeSpan? Parse(string? gameDate)
    {
        var parts = gameDate?.Split('.');
        return parts is { Length: 3 }
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m < 60
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s < 60
            ? new TimeSpan(h, m, s)
            : null;
    }
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace EssExplorer.Core.Library;

/// <summary>
/// What Skyrim SE/AE puts in a save's file name:
/// <c>Save7_9CA29144_1_416C64726963_Tamriel_001814_20261127100835_13_1.ess</c> is save kind and
/// number, character ID (8 hex digits, fixed for a playthrough), an unknown digit, the player name
/// in hex, location, play time (hhhmmss), local save time, level and an unknown digit.
/// Only the character ID is relied on; the header holds the rest.
/// </summary>
public sealed partial record SaveFileName(string Kind, int? Number, string CharacterId)
{
    [GeneratedRegex(@"^(?<kind>[A-Za-z]+)(?<num>\d*)_(?<id>[0-9A-Fa-f]{8})_", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>Parse a file name (with or without directory); null when it does not follow the pattern.</summary>
    public static SaveFileName? TryParse(string path)
    {
        var m = Pattern().Match(Path.GetFileName(path));
        if (!m.Success)
        {
            return null;
        }

        var num = int.TryParse(m.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null;
        return new SaveFileName(m.Groups["kind"].Value, num, m.Groups["id"].Value.ToUpperInvariant());
    }
}

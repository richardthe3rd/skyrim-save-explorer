using System.Text.RegularExpressions;
using EssExplorer.Core.GameData;

namespace EssExplorer.Core.Explorer;

/// <summary>What a name in the explorer record says about the record behind it.</summary>
public static partial class ShownNames
{
    // 8 hex digits, perhaps with a perk's rank after it ("0401CAEA r2"), as UnresolvedForms reads them.
    [GeneratedRegex(@"^[0-9A-F]{8}( r\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex FormIdPattern();

    [GeneratedRegex(@"\s", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^(dun|DLC|MS\d|MG\d|DA\d|Dialogue|WI|CW|BYOH|Tutorial|Patch|Achievements|Freeform)", RegexOptions.CultureInvariant)]
    private static partial Regex InternalQuestPrefix();

    /// <summary>A name that is still a bare form ID (the game's files give it no name), perhaps with a perk's rank.</summary>
    public static bool IsFormId(string s) => FormIdPattern().IsMatch(s);

    /// <summary>A record's editor ID shown because it has no name (see <see cref="PluginFormNames.IsEditorIdName"/>).</summary>
    public static bool IsEditorId(string s) => PluginFormNames.IsEditorIdName(s);

    /// <summary>
    /// No real name: a bare form ID, or a record's editor ID shown in its place (the record has no
    /// name in the game's files).
    /// </summary>
    public static bool HasNoName(string s) => IsFormId(s) || IsEditorId(s);

    /// <summary>
    /// Whether a quest is one a player would recognise. HEURISTIC: a name with a space in it, not an editor ID, and
    /// not starting with the prefixes Skyrim.esm's internal quests (dungeon, dialogue and radiant controllers) use.
    /// </summary>
    public static bool IsPlayerFacingQuest(string name) =>
        !IsEditorId(name) && Whitespace().IsMatch(name) && !InternalQuestPrefix().IsMatch(name);
}

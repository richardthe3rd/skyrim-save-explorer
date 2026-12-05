using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using EssExplorer.Core.Explorer;
using EssExplorer.Core.GameData;

namespace EssExplorer.App.Services;

/// <summary>The save shown when the report was made, and what was read for it.</summary>
/// <param name="Title">Such as "Save 7" (not the file name, which holds the player's name in hex).</param>
/// <param name="Explorer">Its explorer record.</param>
/// <param name="Plugins">The save's plugin list.</param>
/// <param name="LightPlugins">The save's light plugin list.</param>
/// <param name="Game">The plugins' names, or null when there is no Data folder.</param>
public sealed record ShownSave(string Title, Core.Explorer.ExplorerRecord Explorer, IReadOnlyList<string> Plugins, IReadOnlyList<string> LightPlugins, PluginFormNames? Game);

/// <summary>Everything the report says, gathered by the main view model.</summary>
public sealed record DiagnosticsInput
{
    public string? SettingsFile { get; init; }

    public string? SettingsError { get; init; }

    public required string SavesFolder { get; init; }

    public bool SavesFolderChosen { get; init; }

    public string? DataFolder { get; init; }

    /// <summary>"chosen in settings", or how the search found it; null when not found.</summary>
    public string? DataFolderFoundBy { get; init; }

    public int DataFolderTried { get; init; }

    public string Language { get; init; } = "English";

    public int Characters { get; init; }

    public int Saves { get; init; }

    public ShownSave? Shown { get; init; }

    /// <summary>Saves the Timeline could not read, as "title: message".</summary>
    public IReadOnlyList<string> TimelineFailures { get; init; } = [];

    public IReadOnlyList<(DiagnosticEvent Event, int Count)> Events { get; init; } = [];

    public int EventsDropped { get; init; }

    /// <summary>The user's home folder, shown as ~ wherever it appears.</summary>
    public string? Home { get; init; }

    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}

/// <summary>
/// A plain-text report of where the app looked, what it read and what it could not, made to be
/// copied and pasted into a bug report or a chat. It holds no player name or file names of saves;
/// the home folder is shown as <c>~</c>.
/// </summary>
public static partial class DiagnosticsReport
{
    /// <summary>Unnamed forms listed at most; the rest are counted.</summary>
    public const int MaxUnnamed = 300;

    public static string AppVersion =>
        typeof(DiagnosticsReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(DiagnosticsReport).Assembly.GetName().Version?.ToString() ?? "unknown";

    public static string Build(DiagnosticsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var s = new StringBuilder();
        Line(s, "Skyrim Save Explorer diagnostics");
        Line(s, $"App {AppVersion}; {RuntimeInformation.FrameworkDescription}; {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}");
        Line(s, $"Made {input.At:yyyy-MM-dd HH:mm zzz}. The home folder is shown as ~; no player or save file names are included.");

        Line(s);
        Line(s, "## Folders");
        Line(s, input.SettingsFile is null ? "Settings: in memory only" : $"Settings: {input.SettingsFile}" + (input.SettingsError is null ? "" : $" (not read: {input.SettingsError}; defaults used)"));
        Line(s, $"Saves folder ({(input.SavesFolderChosen ? "chosen in settings" : "default")}): {input.SavesFolder}");
        Line(s, $"  {input.Characters} character(s), {input.Saves} save(s)");
        Line(s, input.DataFolder is null
            ? $"Game Data folder: not found ({input.DataFolderTried} game folder(s) tried); so forms show as their IDs"
            : $"Game Data folder: {input.DataFolder}");
        if (input.DataFolder is not null)
        {
            Line(s, $"  found as: {input.DataFolderFoundBy ?? "unknown"}" + (input.DataFolderTried > 0 ? $" ({input.DataFolderTried} game folder(s) tried)" : ""));
        }

        Line(s, $"Strings language: {input.Language}");

        if (input.Shown is { } shown)
        {
            Shown(s, shown);
        }
        else
        {
            Line(s);
            Line(s, "## Shown save");
            Line(s, "None.");
        }

        if (input.TimelineFailures.Count > 0)
        {
            Line(s);
            Line(s, "## Timeline: saves not read");
            foreach (var f in input.TimelineFailures)
            {
                Line(s, f);
            }
        }

        Line(s);
        Line(s, "## Problems since the app started");
        if (input.Events.Count == 0)
        {
            Line(s, "None.");
        }

        if (input.EventsDropped > 0)
        {
            Line(s, $"({input.EventsDropped} older problem(s) not kept)");
        }

        foreach (var (e, count) in input.Events)
        {
            Line(s, $"{e.At:HH:mm:ss} [{e.Area}] {e.Message}" + (count > 1 ? $" (x{count})" : ""));
        }

        return Redact(SaveFileNames().Replace(s.ToString(), "$1_…"), input.Home);
    }

    /// <summary>
    /// <paramref name="message"/> (an exception's, say) with the save's full path and file name put as
    /// <see cref="SaveFileLabel"/>: an I/O error's message holds the path, and the file name the player's name.
    /// </summary>
    public static string Scrub(string message, string path)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(path);
        var label = SaveFileLabel(path);
        var name = Path.GetFileName(path);
        var scrubbed = path.Length > 0 ? message.Replace(path, label, StringComparison.OrdinalIgnoreCase) : message;
        return name.Length > 0 ? scrubbed.Replace(name, label, StringComparison.OrdinalIgnoreCase) : scrubbed;
    }

    /// <summary>
    /// Backstop for <see cref="Scrub"/>: an SE/AE save file name anywhere in the report
    /// (<c>Save7_9CA29144_0_426F62…</c>, the player's name in hex after the character ID), kept to its start.
    /// </summary>
    [GeneratedRegex(@"\b(Save\d+|Quicksave\d*|Autosave\d+)_[0-9A-Fa-f]{8}_[^\s'""\\/]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaveFileNames();

    private static void Shown(StringBuilder s, ShownSave shown)
    {
        var header = shown.Explorer.Header;
        Line(s);
        Line(s, "## Shown save");
        Line(s, $"{shown.Title}: level {header.Level}, save format version {header.Version}, " +
            $"{shown.Plugins.Count} plugin(s), {shown.LightPlugins.Count} light plugin(s)");
        Line(s, shown.Explorer.PlayerStateError is { } error
            ? $"Player state (inferred layout): not read: {error}"
            : "Player state (inferred layout): read");

        Line(s);
        Line(s, "## Plugins (the save's load order)");
        if (shown.Game is null)
        {
            Line(s, "Not read: no game Data folder.");
            foreach (var (p, i) in shown.Plugins.Select((p, i) => (p, i)))
            {
                Line(s, Inv($"{i:X2}      {p}"));
            }

            foreach (var (p, i) in shown.LightPlugins.Select((p, i) => (p, i)))
            {
                Line(s, Inv($"FE:{i:X3}  {p}"));
            }
        }
        else
        {
            foreach (var p in shown.Game.Plugins)
            {
                var slot = p.Light ? Inv($"FE:{p.Index:X3}") : Inv($"{p.Index:X2}    ");
                var what = p.Result switch
                {
                    PluginReadResult.Read => Inv($"read: {p.Named} named of {p.Records} records") + (p.Localized ? " (localised)" : ""),
                    PluginReadResult.NoStrings => Inv($"read, names missing: {p.Note}; {p.Records} records"),
                    PluginReadResult.Missing => $"MISSING: {p.Note}",
                    _ => $"FAILED: {p.Note}",
                };
                Line(s, $"{slot}  {p.Name}  {what}");
            }
        }

        var flat = shown.Explorer.ToRecord(); // walked as a tree: every string a name could be in
        var unresolved = UnresolvedForms.Find(flat);
        Line(s);
        Line(s, "## Names");
        Line(s, Inv($"From the game's plugins: {shown.Game?.Count ?? 0}"));
        Line(s, Inv($"Forms shown without a name in this save: {unresolved.Count}"));
        Line(s, Inv($"Entries shown by editor ID (the record has no name in the game's files): {EditorIdNames(flat)}"));
        if (unresolved.Count == 0)
        {
            return;
        }

        Line(s);
        Line(s, "## Unnamed forms");
        Line(s, "Form ID | owner (load order slot, plugin) | the plugin's record | where it appears");
        Line(s, "(Forms whose plugin was read come first: a plugin that was not read explains the rest.)");
        var ordered = unresolved.OrderBy(f => shown.Game is { } g && OwnerNotRead(f.FormId, g)); // stable: keeps the save's order within each
        foreach (var form in ordered.Take(MaxUnnamed))
        {
            var places = string.Join(", ", form.Places.Select(p => p.Place + (p.Count > 1 ? Inv($" x{p.Count}") : "")));
            Line(s, $"{form.FormId:X8} | {UnresolvedForms.Owner(form.FormId, shown.Plugins, shown.LightPlugins)} | {Record(form.FormId, shown)} | {places}");
        }

        if (unresolved.Count > MaxUnnamed)
        {
            Line(s, Inv($"… and {unresolved.Count - MaxUnnamed} more"));
        }

        Line(s);
        Line(s, "\"not among the records read\": the reader skips the CELL, DIAL, NAVI and LAND groups and most of each world,");
        Line(s, "and keeps only records with an editor ID or a name; forms the save itself created (FF) are in no plugin.");
    }

    private static int EditorIdNames(object? value) => value switch
    {
        Core.Decoding.Record r => r.Values.Sum(EditorIdNames),
        List<object?> l => l.Sum(EditorIdNames),
        string t => PluginFormNames.IsEditorIdName(t) ? 1 : 0,
        _ => 0,
    };

    private static string Record(uint formId, ShownSave shown)
    {
        if (formId >> 24 == 0xFF)
        {
            return "created in the save";
        }

        if (shown.Game is not { } game)
        {
            return "plugins not read";
        }

        if (game.Unnamed(formId) is { } u)
        {
            return $"{u.Type} {(u.EditorId is { Length: > 0 } editorId ? editorId : "(no editor ID)")}, last defined in {u.Plugin}: {u.Reason}";
        }

        return OwnerNotRead(formId, game) ? "its plugin was not read" : "not among the records read";
    }

    /// <summary>The plugin that owns <paramref name="formId"/> is missing or could not be read.</summary>
    private static bool OwnerNotRead(uint formId, PluginFormNames game)
    {
        var owner = formId >> 24 == 0xFE
            ? game.Plugins.FirstOrDefault(p => p.Light && p.Index == ((formId >> 12) & 0xFFF))
            : game.Plugins.FirstOrDefault(p => !p.Light && p.Index == formId >> 24);
        return owner is { Result: PluginReadResult.Missing or PluginReadResult.Failed };
    }

    /// <summary>
    /// A save file named without the player's name: SE/AE names (<c>Save7_9CA29144_…</c>) and LE names
    /// (<c>Save 185 - Name  Location  02.17.49.ess</c>) both start with the save kind and number, and
    /// both carry the name after it, so only that start is kept. Other file names are not shown.
    /// </summary>
    public static string SaveFileLabel(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = Path.GetFileName(path);
        return SaveKind().Match(name) is { Success: true } m
            ? $"a save file named \"{m.Value}…\""
            : $"a {Path.GetExtension(name)} file in the saves folder";
    }

    [GeneratedRegex(@"^(Save|Quicksave|Autosave)[ ]?\d*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaveKind();

    /// <summary>Show <paramref name="home"/> as ~ (either slash; case ignored, as on Windows).</summary>
    public static string Redact(string text, string? home)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrEmpty(home) || home.Length < 3)
        {
            return text;
        }

        // Either slash between the parts, and only the whole folder name (not /home/someoneelse or
        // /home/bob.old): what follows is a separator, punctuation, or a full stop ending a sentence.
        var parts = home.TrimEnd('\\', '/').Split('\\', '/');
        var pattern = string.Join(@"[\\/]", parts.Select(Regex.Escape)) + @"(?=$|[\\/\s:;,)\]""'!?]|\.(?:\s|$))";
        return Regex.Replace(text, pattern, "~", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    private static string Inv(FormattableString f) => f.ToString(CultureInfo.InvariantCulture);

    private static void Line(StringBuilder s, string text = "") => s.Append(text).Append('\n');
}

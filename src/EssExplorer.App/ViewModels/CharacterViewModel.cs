using Avalonia.Media.Imaging;
using EssExplorer.Core.Library;

namespace EssExplorer.App.ViewModels;

/// <summary>One playthrough in the character picker.</summary>
public sealed class CharacterViewModel
{
    public CharacterViewModel(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);
        Key = character.Key;
        Name = character.Name;
        Saves = [.. character.Saves.Select(s => new SaveViewModel(s))];
        History = [.. Saves.Reverse()];
        var latest = character.Latest.Header;
        Subtitle = $"Level {latest.PlayerLevel} · {Saves.Count} save{(Saves.Count == 1 ? "" : "s")}";
    }

    public string Key { get; }

    public string Name { get; }

    public string Subtitle { get; }

    /// <summary>The saves, newest first.</summary>
    public IReadOnlyList<SaveViewModel> Saves { get; }

    /// <summary>The same saves oldest first, for the strip that reads left to right like a timeline.</summary>
    public IReadOnlyList<SaveViewModel> History { get; }

    public Bitmap? Thumbnail => Saves[0].Thumbnail;
}

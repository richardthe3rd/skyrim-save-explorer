using Avalonia.Media.Imaging;
using EssExplorer.App.Services;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Library;

namespace EssExplorer.App.ViewModels;

/// <summary>One save in the list, from its header only.</summary>
public sealed class SaveViewModel
{
    private readonly Lazy<Bitmap?> thumbnail;

    public SaveViewModel(SaveSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Summary = summary;
        var h = summary.Header;
        var name = SaveFileName.TryParse(summary.Path);
        Title = name switch
        {
            { Kind: "Save" } => $"Save {h.SaveNumber}",
            { Kind: "Quicksave" } => "Quicksave",
            { Kind: "Autosave", Number: { } n } => $"Autosave {n}",
            { Kind: var k } => k,
            null => System.IO.Path.GetFileNameWithoutExtension(summary.Path),
        };
        // A renamed file's title is its file name, which may hold the player's name.
        ReportTitle = name is null ? $"Save {h.SaveNumber} (renamed file)" : Title;
        Subtitle = $"Level {h.PlayerLevel} · {h.PlayerLocation}";
        SavedAt = h.TryGetSavedAt(out var utc) ? Formats.SavedAt(utc) : "Save time unreadable";
        Played = $"{Formats.PlayTime(h.Played, h.GameDate)} played";
        thumbnail = new(
            () => Screenshots.ToBitmap(summary.Thumbnail.Rgba, (uint)summary.Thumbnail.Width, (uint)summary.Thumbnail.Height),
            LazyThreadSafetyMode.None);
    }

    public SaveSummary Summary { get; }

    public string Path => Summary.Path;

    public string Title { get; }

    /// <summary>The title for the diagnostics report: <see cref="Title"/>, unless that is the file name.</summary>
    public string ReportTitle { get; }

    public string Subtitle { get; }

    /// <summary>Local time the save was made.</summary>
    public string SavedAt { get; }

    public string Played { get; }

    /// <summary>The header screenshot, scaled down (<see cref="Core.Decoding.Thumbnail"/>), made on first use.</summary>
    public Bitmap? Thumbnail => thumbnail.Value;
}

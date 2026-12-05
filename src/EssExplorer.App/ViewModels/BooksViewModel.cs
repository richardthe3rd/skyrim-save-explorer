using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

public sealed record BookRow(string Title, bool SkillBook, string FormId, bool Unnamed);

/// <summary>The Books tab: books the save marks as read (explorer record <c>books_read</c>).</summary>
public sealed partial class BooksViewModel : ObservableObject
{
    private readonly List<BookRow> all;

    public BooksViewModel(ExplorerRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        all = [.. record.BooksRead
            .Select(b => new BookRow(b.Name, b.SkillBook, b.Id, Formats.HasNoName(b.Name)))
            .OrderBy(b => b.Unnamed).ThenBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase)];
        var skill = all.Count(b => b.SkillBook);
        Summary = $"{all.Count} read, {skill} of them skill books";
        if (record.Stats.TryGetValue("Books Read", out var read) && record.Stats.TryGetValue("Skill Books Read", out var skillRead))
        {
            Summary += $" (game statistics: Books Read {Formats.Number(read)}, Skill Books Read {Formats.Number(skillRead)})";
        }

        Refresh();
    }

    public static string Help =>
        "A book counts as read when its change record carries the read flag, and as a skill book when it also " +
        "carries the flag for a book that teaches a skill (UESP's change-form flags). In the saves checked so far the " +
        "game's Books Read statistic counts only the books that are not skill books: observed, not documented. " + Formats.UnnamedHelp;

    public bool HasAny => all.Count > 0;

    public string Summary { get; }

    public ObservableCollection<BookRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial bool SkillBooksOnly { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; } = "";

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnSkillBooksOnlyChanged(bool value) => Refresh();

    private void Refresh()
    {
        var q = Search.Trim();
        var rows = all
            .Where(b => !SkillBooksOnly || b.SkillBook)
            .Where(b => q.Length == 0 || b.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || b.FormId.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Formats.Replace(Rows, rows);
        Note = $"{rows.Count} shown";
    }
}

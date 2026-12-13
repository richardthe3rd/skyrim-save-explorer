using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.ViewModels;

public sealed record BookRow(string Title, bool SkillBook, string FormId, bool Unnamed)
{
    /// <summary>What a screen reader says for the title: the skill book mark is a picture, so it is said in words.</summary>
    public string AccessibleTitle => SkillBook ? $"{Title}, skill book" : Title;
}

/// <summary>The Books tab: books the save marks as read (explorer record <c>books_read</c>).</summary>
public sealed partial class BooksViewModel : ObservableObject
{
    private readonly List<BookRow> all;

    public BooksViewModel(ExplorerRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        TitleColumn = new SortColumn("Title", false, OnSort);
        FormIdColumn = new SortColumn("Form ID", false, OnSort);
        all = [.. record.BooksRead
            .Select(b => new BookRow(b.Name, b.SkillBook, b.Id, ShownNames.HasNoName(b.Name)))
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

    public SortColumn TitleColumn { get; }

    public SortColumn FormIdColumn { get; }

    private SortColumn[] Columns => [TitleColumn, FormIdColumn];

    public bool HasAny => all.Count > 0;

    public string Summary { get; }

    public ObservableCollection<BookRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial bool SkillBooksOnly { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; } = "";

    /// <summary>Why the list shows nothing; null when it shows something.</summary>
    [ObservableProperty]
    public partial EmptyState? Empty { get; private set; }

    /// <summary>What the tab says when the save marks no book as read.</summary>
    public static EmptyState NoneRead { get; } = new("No books read", "The save marks no book as read.");

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnSkillBooksOnlyChanged(bool value) => Refresh();

    private void Refresh()
    {
        var q = Search.Trim();
        var rows = all
            .Where(b => !SkillBooksOnly || b.SkillBook)
            .Where(b => q.Length == 0 || b.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || b.FormId.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Formats.Replace(Rows, Sort(rows));
        Note = $"{rows.Count} shown";
        Empty = rows.Count > 0 ? null
            : q.Length > 0 ? EmptyState.NoMatch(q)
            : new EmptyState("No skill books", "None of the books read in this save is a skill book.");
    }

    private void OnSort(SortColumn column)
    {
        SortColumn.Step(column, Columns);
        Refresh();
    }

    /// <summary>By the column the user chose, then by title; with none chosen, named books first, by title.</summary>
    private List<BookRow> Sort(List<BookRow> rows)
    {
        var byTitle = StringComparer.CurrentCultureIgnoreCase;
        var column = Columns.FirstOrDefault(c => c.Ascending is not null);
        if (column is null)
        {
            return rows; // already in the table's own order
        }

        var sorted = column == FormIdColumn
            ? (column.IsDescending ? rows.OrderByDescending(b => b.FormId, byTitle) : rows.OrderBy(b => b.FormId, byTitle))
            : (column.IsDescending ? rows.OrderByDescending(b => b.Title, byTitle) : rows.OrderBy(b => b.Title, byTitle));
        return [.. sorted.ThenBy(b => b.Title, byTitle)];
    }
}

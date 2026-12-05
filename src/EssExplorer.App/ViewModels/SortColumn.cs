using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace EssExplorer.App.ViewModels;

/// <summary>
/// A table column the user can sort by clicking its header: the first click sorts in the column's natural direction,
/// the second reverses it, the third goes back to the table's own order.
/// </summary>
public sealed partial class SortColumn(string name, bool descendingFirst, Action<SortColumn> clicked) : ObservableObject
{
    public string Name { get; } = name;

    public bool DescendingFirst { get; } = descendingFirst;

    /// <summary>True ascending, false descending, null not sorted by this column.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAscending), nameof(IsDescending), nameof(SortLabel))]
    public partial bool? Ascending { get; set; }

    public bool IsAscending => Ascending == true;

    public bool IsDescending => Ascending == false;

    /// <summary>The header's automation name, so a screen reader says the sort.</summary>
    public string SortLabel => Ascending switch
    {
        true => $"{Name}, sorted ascending",
        false => $"{Name}, sorted descending",
        null => $"Sort by {Name}",
    };

    /// <summary>Step this column's sort and clear the others in its table.</summary>
    public static void Step(SortColumn column, IEnumerable<SortColumn> table)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(table);
        var first = !column.DescendingFirst;
        column.Ascending = column.Ascending switch
        {
            null => first,
            var a when a == first => !first,
            _ => null,
        };
        foreach (var other in table.Where(c => c != column))
        {
            other.Ascending = null;
        }
    }

    [RelayCommand]
    private void Sort() => clicked(this);
}

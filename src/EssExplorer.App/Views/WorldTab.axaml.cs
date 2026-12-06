using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Views;

public sealed partial class WorldTab : UserControl
{
    public WorldTab() => InitializeComponent();

    /// <summary>Open the Map tab with the clicked place's marker picked.</summary>
    private void ShowOnMap(object? sender, RoutedEventArgs e)
    {
        if (DataContext is WorldViewModel { Map: { } map } && (sender as Control)?.DataContext is ClearedPlace { Marker: { } marker })
        {
            map.Show(marker);
            SelectMapSection();
        }
    }

    private void OpenMap(object? sender, RoutedEventArgs e)
    {
        if (DataContext is WorldViewModel { Map: { } map })
        {
            map.Selected = null;
            SelectMapSection();
        }
    }

    private void SelectMapSection()
    {
        if (this.FindAncestorOfType<TabControl>() is { } tabs
            && tabs.Items.OfType<TabItem>().FirstOrDefault(t => (string?)t.Header == "Map") is { } mapTab)
        {
            tabs.SelectedItem = mapTab;
        }
    }
}

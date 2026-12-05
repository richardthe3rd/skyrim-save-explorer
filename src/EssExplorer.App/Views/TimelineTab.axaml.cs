using Avalonia.Controls;
using Avalonia.VisualTree;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Views;

public sealed partial class TimelineTab : UserControl
{
    public TimelineTab()
    {
        InitializeComponent();

        // The tab's content exists only while the tab is shown: start reading the saves then, not before.
        DataContextChanged += (_, _) => Start();
        AttachedToVisualTree += (_, _) => Start();
    }

    private void Start()
    {
        if (DataContext is TimelineViewModel vm && this.IsAttachedToVisualTree())
        {
            _ = vm.EnsureLoadedAsync();
        }
    }
}

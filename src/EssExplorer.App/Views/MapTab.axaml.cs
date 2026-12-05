using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Views;

public sealed partial class MapTab : UserControl
{
    private MapViewModel? watched;

    public MapTab()
    {
        InitializeComponent();

        // The tab's content exists only while the tab is shown: read the saves for the trail then.
        DataContextChanged += (_, _) => Start();
        AttachedToVisualTree += (_, _) => Start();
        DetachedFromVisualTree += (_, _) => Watch(null);
    }

    private async void Start()
    {
        if (DataContext is not MapViewModel vm || !this.IsAttachedToVisualTree())
        {
            return;
        }

        Watch(vm);
        await vm.LoadTrailAsync();
    }

    /// <summary>Redraw the map when a toggle, a slider, the picture or the trail changes.</summary>
    private void Watch(MapViewModel? vm)
    {
        if (watched is not null)
        {
            watched.PropertyChanged -= Redraw;
            watched.Image.PropertyChanged -= Redraw;
        }

        watched = vm;
        if (vm is not null)
        {
            vm.PropertyChanged += Redraw;
            vm.Image.PropertyChanged += Redraw;
        }
    }

    private void Redraw(object? sender, PropertyChangedEventArgs e) => MapCanvas.Refresh();

    private async void ChoosePicture(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MapViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a map picture",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            vm.Image.Load(path);
        }
    }

    private void RemovePicture(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MapViewModel vm)
        {
            vm.Image.Remove();
        }
    }
}

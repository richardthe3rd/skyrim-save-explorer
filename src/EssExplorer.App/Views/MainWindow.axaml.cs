using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Views;

public sealed partial class MainWindow : Window
{
    private MainWindowViewModel? subscribed;

    public MainWindow() => InitializeComponent();

    private MainWindowViewModel Vm => (MainWindowViewModel)DataContext!;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        subscribed?.MapImage.FlushPendingSave(); // a map slider moved just before closing
        base.OnClosing(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (subscribed is not null)
        {
            subscribed.PropertyChanged -= OnVmPropertyChanged;
        }

        subscribed = DataContext as MainWindowViewModel;
        if (subscribed is not null)
        {
            subscribed.PropertyChanged += OnVmPropertyChanged;
            ApplyTheme(subscribed.Theme);
        }

        base.OnDataContextChanged(e);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.Theme))
        {
            ApplyTheme(Vm.Theme);
        }
    }

    private static void ApplyTheme(string theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }

    /// <summary>
    /// The menu's shortcuts (the native menu only labels them), Find, and Ctrl+Tab between sections. Ctrl on Windows
    /// and Linux, Cmd on macOS, except Ctrl+Tab, which is Ctrl everywhere.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainWindowViewModel)
        {
            return;
        }

        var command = Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;
        if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
        {
            Vm.RefreshCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.O && e.KeyModifiers == command)
        {
            OpenSaveFile(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == command)
        {
            e.Handled = FocusSearch();
        }
        else if (e.Key == Key.Tab && (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.Control && DetailsView.IsVisible)
        {
            // Ctrl+Tab and Ctrl+Shift+Tab step through the sections, wrapping, as in other tabbed apps.
            var tabs = DetailsView.Tabs;
            var count = tabs.ItemCount;
            var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? count - 1 : 1;
            tabs.SelectedIndex = (Math.Max(tabs.SelectedIndex, 0) + step) % count;
            e.Handled = true;
        }
    }

    /// <summary>Put the caret in the shown tab's search box, if it has one.</summary>
    internal bool FocusSearch()
    {
        var box = DetailsView.GetVisualDescendants().OfType<TextBox>()
            .FirstOrDefault(t => t.IsEffectivelyVisible && t.PlaceholderText is not null);
        if (box is null)
        {
            return false;
        }

        box.Focus(NavigationMethod.Tab);
        box.SelectAll();
        return true;
    }

    /// <summary>Close the character picker once a character is chosen.</summary>
    private void CharacterPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0)
        {
            CharacterButton.Flyout?.Hide();
        }
    }

    private async void ChooseSavesFolder(object? sender, EventArgs e)
    {
        var folder = await PickFolder("Choose the Skyrim saves folder", Vm.SavesFolder);
        if (folder is not null)
        {
            await Vm.ChangeSavesFolderAsync(folder);
        }
    }

    private void ChooseDataFolderLink(object? sender, RoutedEventArgs e) => ChooseDataFolder(sender, e);

    private async void ChooseDataFolder(object? sender, EventArgs e)
    {
        var folder = await PickFolder("Choose the game's Data folder", Vm.DataFolder);
        if (folder is not null)
        {
            Vm.ChangeDataFolder(folder);
        }
    }

    private async void OpenSaveFile(object? sender, EventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a Skyrim save",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Skyrim saves") { Patterns = ["*.ess"] }],
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Vm.SavesFolder),
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (path is not null)
        {
            await Vm.OpenFileAsync(path);
        }
    }

    private void Exit(object? sender, EventArgs e) => Close();

    private void ShowShownSaveInFolder(object? sender, EventArgs e) => ShowInFolder(Vm.Details?.Path);

    /// <summary>From a save's context menu in the strip: that save, not necessarily the shown one.</summary>
    private void ShowSaveInFolder(object? sender, RoutedEventArgs e) =>
        ShowInFolder(((sender as Control)?.DataContext as SaveViewModel)?.Path);

    /// <summary>Open a save's folder: in Explorer with the file selected, elsewhere the folder itself.</summary>
    private async void ShowInFolder(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { "/select," + path } });
            return;
        }

        if (Path.GetDirectoryName(path) is { } dir)
        {
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
        }
    }

    /// <summary>Copy a fresh diagnostics report; the clipboard is Avalonia's, so this works wherever the app runs.</summary>
    private async void CopyDiagnostics(object? sender, RoutedEventArgs e)
    {
        Vm.RefreshDiagnostics();
        const string Unavailable = "The clipboard is not available; select the report's text and copy it.";
        if (Clipboard is not { } clipboard)
        {
            Vm.Status = Unavailable;
            return;
        }

        try
        {
            await clipboard.SetTextAsync(Vm.DiagnosticsText);
            Vm.Status = "Diagnostics report copied.";
        }
#pragma warning disable CA1031 // async void: a platform clipboard failure would otherwise end the app
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Vm.Status = Unavailable;
            Vm.Log.Add("clipboard", $"the report could not be copied: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task<string?> PickFolder(string title, string? start)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start is null ? null : await StorageProvider.TryGetFolderFromPathAsync(start),
        });
        return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
    }
}

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;
using EssExplorer.App.Views;

namespace EssExplorer.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel(AppSettings.Load(), new GameLocator());
            desktop.MainWindow = new MainWindow { DataContext = vm };
            _ = vm.RefreshAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}

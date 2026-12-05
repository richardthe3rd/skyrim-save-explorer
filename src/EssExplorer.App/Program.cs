using Avalonia;

namespace EssExplorer.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Also used by the XAML previewer. No bundled font: the system's UI font (Segoe UI on Windows,
    // San Francisco on macOS, the desktop's font on Linux) is what native apps use.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

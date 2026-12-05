using Avalonia;
using Avalonia.Headless;
using EssExplorer.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace EssExplorer.App.Tests;

/// <summary>The real App (styles, theme) on the headless platform, drawn with Skia so frames can be captured.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

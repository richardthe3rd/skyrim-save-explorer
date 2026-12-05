using System.Buffers.Binary;
using System.Text;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;
using EssExplorer.App.Views;
using EssExplorer.Core.Library;

namespace EssExplorer.App.Tests;

internal sealed class FixedLocator(string savesFolder, string? dataFolder = null) : IGameLocator
{
    public string DefaultSavesFolder => savesFolder;

    public DataFolderSearch FindDataFolder() => new(dataFolder, dataFolder is null ? null : "a test folder", 1);
}

/// <summary>A temporary directory, deleted on dispose.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "essexplorer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

internal static class Ui
{
    public static string RepoRoot { get; } = FindRoot();

    public static string TestSaves => Path.Combine(RepoRoot, "testdata", "saves");

    public static string Save7 => Directory.GetFiles(TestSaves, "Save7_*.ess").Single();

    /// <summary>
    /// Open the main window on <paramref name="savesFolder"/> and wait for the scan and the first decode. With
    /// <paramref name="dataFolder"/>, names come from the plugins there (see <see cref="TestGame"/>).
    /// </summary>
    public static async Task<(MainWindow Window, MainWindowViewModel Vm)> OpenAsync(string savesFolder, int width = 1400, int height = 860, string? dataFolder = null)
    {
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(savesFolder, dataFolder));
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        await vm.RefreshAsync();
        await vm.PendingLoad;
        Settle();
        return (window, vm);
    }

    /// <summary>Run queued UI work (bindings, layout) so the controls show the view model's state.</summary>
    public static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Move a save's header time by <paramref name="by"/> (found by its value: the 8 bytes occur once in the header area).</summary>
    public static void MoveHeaderTime(string path, TimeSpan by)
    {
        var old = Core.Decoding.SaveFileReader.ReadSave(path).Header.Filetime;
        var bytes = File.ReadAllBytes(path);
        var filetime = BitConverter.GetBytes((ulong)((long)old + by.Ticks));
        var at = FiletimeOffset(bytes, old);
        filetime.CopyTo(bytes, at);
        File.WriteAllBytes(path, bytes);
    }

    private static int FiletimeOffset(byte[] bytes, ulong filetime)
    {
        var needle = BitConverter.GetBytes(filetime);
        for (var i = 0; i + 8 <= bytes.Length; i++)
        {
            if (bytes.AsSpan(i, 8).SequenceEqual(needle))
            {
                return i;
            }
        }

        throw new InvalidOperationException("header time not found");
    }

    /// <summary>Show the details tab with this header.</summary>
    public static void SelectTab(Control root, string header)
    {
        var tabs = Find<TabControl>(root, "Tabs");
        tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => (string?)t.Header == header);
        Settle();
    }

    /// <summary>Open the character button's picker and return its list.</summary>
    public static ListBox OpenCharacterPicker(Control root)
    {
        var button = Find<Button>(root, "CharacterButton");
        var flyout = (Flyout)button.Flyout!;
        flyout.ShowAt(button);
        Settle();
        return (ListBox)flyout.Content!;
    }

    public static T Find<T>(Control root, string name)
        where T : Control =>
        root.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"no {typeof(T).Name} named {name}");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "EssExplorer.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("repository root (EssExplorer.slnx) not found");
    }
}

/// <summary>
/// A stand-in for the game's Data folder: a Skyrim.esm holding only the records the UI tests name, laid out as UESP's
/// Mod File Format describes (record header of 24 bytes, then fields of type, uint16 size and data). The repository
/// ships no game data, so a test that needs a name, an item's group or an ingredient's effects reads them from here.
/// The form IDs are ones the test save holds; names, values and weights are made up, except one location (below).
/// </summary>
internal sealed class TestGame : IDisposable
{
    private readonly TempDir dir = new();

    public TestGame()
    {
        // Magic effects, numbered for this file only: the tests need their names, not their real IDs.
        byte[] Effects(params uint[] ids) => [.. ids.SelectMany(id => Field("EFID", U32(id)).Concat(Field("EFIT", new byte[12])))];
        byte[] ValueWeight(uint value, float weight) => [.. U32(value), .. BitConverter.GetBytes(weight)];
        File.WriteAllBytes(dir.File("Skyrim.esm"), [
            .. Record("TES4", 0, 1, Field("HEDR", new byte[12])),
            .. Group("MGEF",
                Record("MGEF", 0x00F00001, 0, Named("Test Effect A")),
                Record("MGEF", 0x00F00002, 0, Named("Test Effect B")),
                Record("MGEF", 0x00F00003, 0, Named("Test Effect C")),
                Record("MGEF", 0x00F00004, 0, Named("Test Effect D"))),
            .. Group("MISC", Record("MISC", 0x0000000F, 0, [.. Named("Test Coins"), .. Field("DATA", ValueWeight(1, 0))])),
            .. Group("WEAP", Record("WEAP", 0x0001397E, 0, [.. Named("Test Dagger"), .. Field("DATA", [.. ValueWeight(10, 2), 0, 0])])),
            .. Group("ARMO", Record("ARMO", 0x00100E0B, 0, [.. Named("Test Ring"), .. Field("DATA", ValueWeight(100, 0.25f))])),
            .. Group("BOOK", Record("BOOK", 0x0001AFE9, 0, [.. Named("Test Book 2920"), .. Field("DATA", [0, 0, 0, 0, .. U32(0), .. ValueWeight(25, 1)])])),
            .. Group("INGR", Record("INGR", 0x0003AD5F, 0, [
                .. Named("Test Ingredient"), .. Field("DATA", ValueWeight(2, 0.1f)), .. Effects(0x00F00001, 0x00F00002, 0x00F00003, 0x00F00004)])),
            .. Group("LCTN", Record("LCTN", 0x00018EE9, 0, Named("Bleak Falls Barrow"))), // a real name: the app's word wall list (ExplorerTables) is keyed by it
        ]);
    }

    /// <summary>The Data folder.</summary>
    public string Path => dir.Path;

    public void Dispose() => dir.Dispose();

    private static byte[] Named(string name) => [.. Field("EDID", "Test\0"u8.ToArray()), .. Field("FULL", [.. Encoding.UTF8.GetBytes(name), 0])];

    private static byte[] Field(string type, byte[] data) => [.. Encoding.ASCII.GetBytes(type), .. BitConverter.GetBytes((ushort)data.Length), .. data];

    private static byte[] U32(uint value) => BitConverter.GetBytes(value);

    private static byte[] Record(string type, uint formId, uint flags, byte[] data)
    {
        var head = new byte[24];
        Encoding.ASCII.GetBytes(type).CopyTo(head, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), formId);
        return [.. head, .. data];
    }

    private static byte[] Group(string type, params byte[][] records)
    {
        byte[] body = [.. records.SelectMany(r => r)];
        var head = new byte[24];
        "GRUP"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)(24 + body.Length));
        Encoding.ASCII.GetBytes(type).CopyTo(head, 8);
        return [.. head, .. body];
    }
}

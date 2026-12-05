using System.Buffers.Binary;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using EssExplorer.App.Services;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Tests;

/// <summary>The diagnostics panel above the status bar and the report it copies.</summary>
public class DiagnosticsTests
{
    // A plugin of its own records (no masters), each with an editor ID and, if given, a name.
    private static byte[] Plugin(string type, params (uint FormId, string EditorId, string? Name)[] records)
    {
        static byte[] Field(string t, byte[] d) => [.. Encoding.ASCII.GetBytes(t), .. BitConverter.GetBytes((ushort)d.Length), .. d];
        static byte[] Z(string s) => [.. Encoding.UTF8.GetBytes(s), 0];
        static byte[] Record(string t, uint id, uint flags, byte[] data)
        {
            var head = new byte[24];
            Encoding.ASCII.GetBytes(t).CopyTo(head, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), flags);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), id);
            return [.. head, .. data];
        }

        byte[] body = [.. records.SelectMany(r => Record(type, r.FormId, 0, [.. Field("EDID", Z(r.EditorId)), .. r.Name is null ? [] : Field("FULL", Z(r.Name))]))];
        var group = new byte[24];
        "GRUP"u8.CopyTo(group);
        BinaryPrimitives.WriteUInt32LittleEndian(group.AsSpan(4), (uint)(24 + body.Length));
        Encoding.ASCII.GetBytes(type).CopyTo(group, 8);
        return [.. Record("TES4", 0, 1, Field("HEDR", new byte[12])), .. group, .. body];
    }

    [AvaloniaFact]
    public async Task The_report_lists_the_plugins_read_and_the_forms_left_without_a_name()
    {
        // Save 7 holds items 05000F77 (ccBGSSSE001-Fish.esm, the sixth plugin) and 06000BC6
        // (ccBGSSSE025-AdvDSGS.esm, the seventh). The first is
        // in no record read; the second is a record with an editor ID and no name.
        using var data = new TempDir();
        var cancel = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(data.File("ccBGSSSE001-Fish.esm"), Plugin("QUST", (0x00000001, "Other", null), (0x000008BF, "", null)), cancel);
        await File.WriteAllBytesAsync(data.File("ccBGSSSE025-AdvDSGS.esm"), Plugin("MISC", (0x00000BC6, "AdvTest", null)), cancel);
        var vm = new MainWindowViewModel(new AppSettings(), new FixedLocator(Ui.TestSaves, data.Path));
        await vm.RefreshAsync();
        await vm.PendingLoad;

        var report = vm.MakeDiagnosticsReport();

        Assert.Contains($"Game Data folder: {DiagnosticsReport.Redact(data.Path, Home)}", report, StringComparison.Ordinal);
        Assert.Contains("found as: a test folder", report, StringComparison.Ordinal);
        Assert.Contains("00      Skyrim.esm  MISSING: not in the Data folder", report, StringComparison.Ordinal);
        Assert.Contains("05      ccBGSSSE001-Fish.esm  read: 0 named of 2 records", report, StringComparison.Ordinal);
        Assert.Contains("05000F77 | 05 ccBGSSSE001-Fish.esm | not among the records read | inventory[].item", report, StringComparison.Ordinal);
        Assert.DoesNotContain("06000BC6 |", report, StringComparison.Ordinal); // shown by its editor ID instead
        Assert.Contains("050008BF | 05 ccBGSSSE001-Fish.esm | QUST (no editor ID), last defined in ccBGSSSE001-Fish.esm: the record has no name (FULL) field", report, StringComparison.Ordinal);
        Assert.Contains("Entries shown by editor ID (the record has no name in the game's files): 1", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Aldric", report, StringComparison.Ordinal); // no player name
        Assert.DoesNotContain(Path.GetFileName(Ui.Save7), report, StringComparison.Ordinal); // nor the save's file name

        var row = Assert.Single(vm.Details!.Inventory, r => r.FormId == "06000BC6");
        Assert.Equal("AdvTest (editor ID)", row.Item);
        Assert.True(row.Unnamed); // outlined and listed after the named items
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [AvaloniaFact]
    public async Task Decode_failures_and_unreadable_files_are_logged_for_the_report()
    {
        using var dir = new TempDir();
        var cancel = TestContext.Current.CancellationToken;
        var blob = await File.ReadAllBytesAsync(Ui.Save7, cancel);
        await File.WriteAllBytesAsync(dir.File(Path.GetFileName(Ui.Save7)), blob[..(blob.Length / 2)], cancel);
        await File.WriteAllTextAsync(dir.File("notes.ess"), "not a save", cancel);

        var (_, vm) = await Ui.OpenAsync(dir.Path);
        var report = vm.MakeDiagnosticsReport();

        Assert.Contains(vm.Log.Snapshot(), e => e.Event.Area == "decode" && e.Event.Message.Contains("could not be read", StringComparison.Ordinal));
        Assert.Contains("a .ess file in the saves folder is not a readable save", report, StringComparison.Ordinal);
        Assert.DoesNotContain("notes.ess", report, StringComparison.Ordinal);
        Assert.Contains("[game data] no Data folder holding Skyrim.esm found", report, StringComparison.Ordinal);
        Assert.Contains("Game Data folder: not found", report, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_status_bar_button_opens_the_panel_and_the_report_is_copied()
    {
        var (window, vm) = await Ui.OpenAsync(Ui.TestSaves);
        var panel = Ui.Find<Border>(window, "DiagnosticsPanel");
        Assert.False(panel.IsVisible);

        Ui.Find<ToggleButton>(window, "DiagnosticsButton").IsChecked = true;
        Ui.Settle();

        Assert.True(panel.IsVisible);
        var text = Ui.Find<TextBox>(window, "DiagnosticsBox").Text;
        Assert.StartsWith("Skyrim Save Explorer diagnostics", text, StringComparison.Ordinal);
        Assert.Contains("## Unnamed forms", text, StringComparison.Ordinal);

        Ui.Find<Button>(window, "CopyDiagnosticsButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Ui.Settle();
        Assert.NotNull(window.Clipboard);
        Assert.Equal(vm.DiagnosticsText, await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard));
        Assert.Equal("Diagnostics report copied.", vm.Status);
    }

    [Theory]
    [InlineData(@"C:\Users\Someone", @"Saves: C:\Users\Someone\Documents\My Games and c:/users/someone/x", "Saves: ~\\Documents\\My Games and ~/x")]
    [InlineData("/home/someone", "/home/someone/.steam and /home/someoneelse", "~/.steam and /home/someoneelse")]
    [InlineData("/home/someone", "0 saves in /home/someone. Game data: none, see [/home/someone]", "0 saves in ~. Game data: none, see [~]")]
    [InlineData("/home/someone", "/home/someone.old and /home/someone.", "/home/someone.old and ~.")]
    public void The_home_folder_is_shown_as_a_tilde(string home, string text, string expected) =>
        Assert.Equal(expected, DiagnosticsReport.Redact(text, home));

    [Theory]
    [InlineData("Save7_9CA29144_1_416C647269632044656C61727565_Tamriel_001814_20261127100835_13_1.ess", "a save file named \"Save7…\"")]
    [InlineData("Save 185 - Some Name  Skyrim  02.17.49.ess", "a save file named \"Save 185…\"")]
    [InlineData("Quicksave0_9CA29144_1_41_Tamriel_001814_20261127100835_13_1.ess", "a save file named \"Quicksave0…\"")]
    [InlineData("notes.ess", "a .ess file in the saves folder")]
    public void Save_file_names_are_cut_before_the_players_name(string file, string label) =>
        Assert.Equal(label, DiagnosticsReport.SaveFileLabel(Path.Combine("x", file)));

    [Fact]
    public void A_saves_path_in_an_error_message_is_cut_before_the_players_name()
    {
        var path = Path.Combine("C:", "Users", "Someone", "Saves", "Save7_9CA29144_1_416C6472_Tamriel_001814_20261127100835_13_1.ess");
        var message = $"The process cannot access the file '{path}' because it is being used by another process.";

        var scrubbed = DiagnosticsReport.Scrub(message, path);

        Assert.Equal("The process cannot access the file 'a save file named \"Save7…\"' because it is being used by another process.", scrubbed);
    }

    [Fact]
    public void The_report_cuts_any_save_file_name_left_in_it()
    {
        var report = DiagnosticsReport.Build(new DiagnosticsInput
        {
            SavesFolder = "saves",
            Events = [(new DiagnosticEvent(DateTimeOffset.Now, "decode", "could not open saves/Quicksave0_9CA29144_1_416C6472_Tamriel.ess"), 1)],
        });

        Assert.Contains("could not open saves/Quicksave0_…", report, StringComparison.Ordinal);
        Assert.DoesNotContain("416C6472", report, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_renamed_save_is_not_named_in_the_report()
    {
        using var dir = new TempDir();
        File.Copy(Ui.Save7, dir.File("Lydia and Aldric backup.ess"));

        var (_, vm) = await Ui.OpenAsync(dir.Path);
        await vm.PendingLoad;
        var report = vm.MakeDiagnosticsReport();

        Assert.Equal("Lydia and Aldric backup", vm.SelectedSave!.Title); // the list still shows the file's name
        Assert.Contains("(renamed file): level", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Lydia", report, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_save_that_fails_to_load_is_not_reported_as_the_previous_one()
    {
        using var dir = new TempDir();
        var cancel = TestContext.Current.CancellationToken;
        var good = dir.File(Path.GetFileName(Ui.Save7));
        var bad = dir.File(Path.GetFileName(Ui.Save7).Replace("Save7_", "Save8_", StringComparison.Ordinal));
        File.Copy(Ui.Save7, good);
        var blob = await File.ReadAllBytesAsync(Ui.Save7, cancel);
        await File.WriteAllBytesAsync(bad, blob[..(blob.Length / 2)], cancel);

        var (_, vm) = await Ui.OpenAsync(dir.Path);
        vm.SelectedSave = vm.SelectedCharacter!.Saves.Single(s => s.Path == good);
        await vm.PendingLoad;
        Assert.Contains("## Plugins", vm.MakeDiagnosticsReport(), StringComparison.Ordinal);

        vm.SelectedSave = vm.SelectedCharacter.Saves.Single(s => s.Path == bad);
        await vm.PendingLoad;
        var report = vm.MakeDiagnosticsReport();

        Assert.NotNull(vm.DetailsError);
        Assert.Contains("## Shown save\nNone.", report, StringComparison.Ordinal);
        Assert.DoesNotContain("## Plugins", report, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Refreshing_does_not_log_the_same_unreadable_save_again()
    {
        using var dir = new TempDir();
        var cancel = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(dir.File("notes.ess"), "not a save", cancel);
        await File.WriteAllTextAsync(dir.File("other.ess"), "nor this", cancel);

        var (_, vm) = await Ui.OpenAsync(dir.Path);
        await vm.RefreshAsync();
        await vm.RefreshAsync();

        var events = vm.Log.Snapshot();
        Assert.Equal(2, events.Count(e => e.Event.Message.Contains("not a readable save", StringComparison.Ordinal)));
        Assert.Single(events, e => e.Event.Area == "game data");
        Assert.All(events, e => Assert.Equal(1, e.Count));
    }

    [Fact]
    public void A_repeated_problem_is_counted_and_the_log_keeps_the_latest()
    {
        var log = new DiagnosticLog(capacity: 2);
        log.Add("a", "one");
        log.Add("a", "one");
        log.Add("b", "two");
        log.Add("c", "three");

        Assert.Equal([("b", 1), ("c", 1)], log.Snapshot().Select(e => (e.Event.Area, e.Count)));
        Assert.Equal(1, log.Dropped);
    }
}

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Real saves (testdata/saves) against the Python reference decoder's output for them
/// (testdata/reference, written by tools/regenerate-reference.sh). The decoder's JSON must match
/// byte for byte; the explorer record must match value for value. Each save is read, and its explorer
/// record built, once for the whole class (<see cref="RealSaves"/>).
/// </summary>
public class RegressionTests
{
    public static TheoryData<string> Saves()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.GetFiles(TestData.SavesDir, "*.ess").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(path));
        }

        return data;
    }

    private static string ReadGz(string path)
    {
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        return reader.ReadToEnd();
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Decoder_output_is_identical_to_the_reference(string name)
    {
        var save = RealSaves.Save(name);
        var types = ChangeFlags.ChangeFormTypes.ToHashSet(StringComparer.Ordinal);
        var actual = JsonOut.Dumps(SaveDecoder.Decode(save, types), null) + "\n";
        var expected = ReadGz(Path.Combine(TestData.ReferenceDir, name + ".decode.json.gz"));
        if (actual != expected)
        {
            var i = 0;
            while (i < Math.Min(actual.Length, expected.Length) && actual[i] == expected[i])
            {
                i++;
            }

            var from = Math.Max(0, i - 200);
            Assert.Fail(
                $"first difference at character {i}\nexpected: …{expected[from..Math.Min(expected.Length, i + 200)]}\n" +
                $"actual:   …{actual[from..Math.Min(actual.Length, i + 200)]}");
        }
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Explorer_record_matches_the_reference(string name)
    {
        var record = RealSaves.Explorer(name).ToRecord();
        using var expected = JsonDocument.Parse(ReadGz(Path.Combine(TestData.ReferenceDir, name + ".explorer.json.gz")));
        using var actual = JsonDocument.Parse(JsonOut.Dumps(record, 1, ensureAscii: true));
        var diffs = new List<string>();
        JsonCompare.Compare(expected.RootElement, actual.RootElement, "", diffs, skip: ["header.screenshot_png_b64"]);
        Assert.True(diffs.Count == 0, string.Join('\n', diffs.Take(20)));
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Leaving_out_the_costly_sections_changes_nothing_else(string name)
    {
        var save = RealSaves.Save(name);
        var all = RealSaves.Explorer(name);
        var light = new ExplorerData().Read(save, ExplorerSections.None);

        Assert.Empty(light.Quests);
        Assert.Empty(light.MapMarkersInferred);
        Assert.Empty(light.FollowerQuestActors);
        Assert.NotEmpty(all.Quests);
        Assert.NotEmpty(all.MapMarkersInferred);
        var rest = all with { Quests = [], MapMarkersInferred = [], FollowerQuestActors = light.FollowerQuestActors };
        using var expected = JsonDocument.Parse(JsonOut.Dumps(rest.ToRecord(), 1, ensureAscii: true));
        using var actual = JsonDocument.Parse(JsonOut.Dumps(light.ToRecord(), 1, ensureAscii: true));
        var diffs = new List<string>();
        JsonCompare.Compare(expected.RootElement, actual.RootElement, "", diffs, skip: []);
        Assert.True(diffs.Count == 0, string.Join('\n', diffs.Take(20)));
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Every_documented_body_decodes_exactly(string name)
    {
        // Every REFR / NPC_ / QUST / FLST body is consumed to its last byte, and every ACHR's
        // documented part decodes except those carrying PackageData (layout undocumented).
        var save = RealSaves.Save(name);
        var ctx = new DecodeContext(save.Resolver);
        var failures = new List<string>();
        foreach (var cf in save.ChangeForms.Where(cf => cf.Type is "REFR" or "NPC_" or "QUST" or "FLST" or "ACHR"))
        {
            try
            {
                SaveDecoder.DecodeChangeForm(cf, ctx);
            }
            catch (DecodeException e) when (cf.Type == "ACHR" && e.Message.Contains("PackageData", StringComparison.Ordinal))
            {
                // known: the AI package data that follows is undocumented
            }
            catch (DecodeException e)
            {
                failures.Add($"{cf.Type} {new FormId(cf.FormId)}: {e.Message}");
            }
        }

        Assert.Empty(failures);
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Corrupted_bodies_fail_only_with_decode_errors(string name)
    {
        // 500 randomly corrupted change forms: decoding may succeed or throw DecodeException,
        // never anything else (an index error or overflow would mean an unchecked read).
        var save = RealSaves.Save(name);
        var ctx = new DecodeContext(save.Resolver);
        var forms = save.ChangeForms.Where(cf => SaveDecoder.DecodedTypes.Contains(cf.Type)).ToList();
        var rng = new Random(20261127);
        for (var i = 0; i < 500; i++)
        {
            var cf = forms[rng.Next(forms.Count)];
            if (cf.Data.Length == 0)
            {
                continue;
            }

            var data = (byte[])cf.Data.Clone();
            for (var k = 0; k < 1 + rng.Next(4); k++)
            {
                data[rng.Next(data.Length)] = (byte)rng.Next(256);
            }

            if (rng.Next(4) == 0)
            {
                data = data[..rng.Next(data.Length)];
            }

            try
            {
                SaveDecoder.DecodeChangeForm(cf with { Data = data, ChangeFlags = rng.Next(8) == 0 ? (uint)rng.Next() : cf.ChangeFlags }, ctx);
            }
            catch (DecodeException)
            {
            }
        }
    }

    /// <summary>
    /// 100 corruptions of the header and File Location Table per save, each decoded in full: most of
    /// the suite's time, so it is in the slow category (see the test project), which CI runs.
    /// </summary>
    [Theory]
    [MemberData(nameof(Saves))]
    [Trait("Category", "Slow")]
    public void Corrupted_files_fail_only_with_decode_errors(string name)
    {
        var blob = File.ReadAllBytes(TestData.Save(name));
        var rng = new Random(1);
        for (var i = 0; i < 100; i++)
        {
            var data = (byte[])blob.Clone();
            data[rng.Next(Math.Min(data.Length, 400))] = (byte)rng.Next(256); // the header and FLT region
            try
            {
                SaveDecoder.Decode(SaveFileReader.DecodeFile(data));
            }
            catch (DecodeException)
            {
            }
        }
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void An_explorer_record_without_global_data_fails_with_a_decode_error(string name)
    {
        // The save's own player in a synthetic save whose global data tables hold only types 0, 1 and
        // 109 (EssBuild): the explorer reads type 3 next, which is missing.
        var real = RealSaves.Save(name);
        var player = real.ChangeForm(RefIdResolver.PlayerRef, ChangeFlags.TypeCodes["ACHR"])!;
        var blob = EssBuild.Build(
            changeForms: [EssBuild.ChangeFormRecord(EssBuild.R(0x14), player.ChangeFlags, player.TypeCode, player.Data)],
            formIdArray: real.FormIdArray);

        var e = Assert.Throws<DecodeException>(() => new ExplorerData().Build(SaveFileReader.DecodeFile(blob)));
        Assert.Contains("global data type 3 (Global Variables) is missing", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Header_summary_matches_full_decode(string name)
    {
        var path = TestData.Save(name);
        var summary = SaveSummaryReader.Read(path);
        var save = RealSaves.Save(name);
        Assert.Equal(save.Header, summary.Header);
        Assert.Equal(Thumbnail.FromScreenshot([.. save.ScreenshotRgba], save.Header.ShotWidth, save.Header.ShotHeight).Rgba, summary.Thumbnail.Rgba);
        // Both test saves have 320x192 screenshots.
        Assert.Equal((160, 96), (summary.Thumbnail.Width, summary.Thumbnail.Height));
        Assert.True(summary.Thumbnail.Rgba.Length < 85_000, "a thumbnail stays off the large object heap");
    }
}

internal static class TestData
{
    public static string RepoRoot { get; } = FindRoot();

    public static string SavesDir => Path.Combine(RepoRoot, "testdata", "saves");

    public static string ReferenceDir => Path.Combine(RepoRoot, "testdata", "reference");

    public static string Save(string name) => Path.Combine(SavesDir, name + ".ess");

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
/// The real saves, each read once and its explorer record (all sections) built once, however many
/// tests use them. Tests must not change what these return.
/// </summary>
internal static class RealSaves
{
    private static readonly ConcurrentDictionary<string, Lazy<SaveFile>> Saves = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<ExplorerRecord>> Records = new(StringComparer.Ordinal);

    public static SaveFile Save(string name) =>
        Saves.GetOrAdd(name, n => new Lazy<SaveFile>(() => SaveFileReader.ReadSave(TestData.Save(n)))).Value;

    public static ExplorerRecord Explorer(string name) =>
        Records.GetOrAdd(name, n => new Lazy<ExplorerRecord>(() => new ExplorerData().Read(Save(n)))).Value;
}

/// <summary>Compares two JSON trees: key order, value kinds, and numbers by their exact text.</summary>
internal static class JsonCompare
{
    public static void Compare(JsonElement expected, JsonElement actual, string path, List<string> diffs, IReadOnlyCollection<string> skip)
    {
        if (expected.ValueKind != actual.ValueKind)
        {
            diffs.Add($"{path}: {expected.ValueKind} vs {actual.ValueKind}");
            return;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                var e = expected.EnumerateObject().Where(p => !skip.Contains(Join(path, p.Name))).ToList();
                var a = actual.EnumerateObject().ToList();
                if (!e.Select(p => p.Name).SequenceEqual(a.Select(p => p.Name)))
                {
                    diffs.Add($"{path}: keys [{string.Join(", ", e.Select(p => p.Name))}] vs [{string.Join(", ", a.Select(p => p.Name))}]");
                    return;
                }

                for (var i = 0; i < e.Count; i++)
                {
                    Compare(e[i].Value, a[i].Value, Join(path, e[i].Name), diffs, skip);
                }

                break;
            case JsonValueKind.Array:
                if (expected.GetArrayLength() != actual.GetArrayLength())
                {
                    diffs.Add($"{path}: length {expected.GetArrayLength()} vs {actual.GetArrayLength()}");
                    return;
                }

                var index = 0;
                foreach (var (x, y) in expected.EnumerateArray().Zip(actual.EnumerateArray()))
                {
                    Compare(x, y, $"{path}[{index++}]", diffs, skip);
                }

                break;
            case JsonValueKind.String:
                if (expected.GetString() != actual.GetString())
                {
                    diffs.Add($"{path}: \"{expected.GetString()}\" vs \"{actual.GetString()}\"");
                }

                break;
            default:
                if (expected.GetRawText() != actual.GetRawText())
                {
                    diffs.Add($"{path}: {expected.GetRawText()} vs {actual.GetRawText()}");
                }

                break;
        }
    }

    private static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;
}

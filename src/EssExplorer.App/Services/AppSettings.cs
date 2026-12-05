using System.Text.Json;
using System.Text.Json.Serialization;

namespace EssExplorer.App.Services;

/// <summary>
/// The user's folder overrides, kept in <c>%APPDATA%\SkyrimSaveExplorer\settings.json</c>. A null folder
/// means "use the detected default".
/// </summary>
public sealed class AppSettings
{
    public string? SavesFolder { get; set; }

    public string? DataFolder { get; set; }

    /// <summary>"System" (follow Windows), "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";

    /// <summary>The picture under the Map tab and how it is aligned.</summary>
    public MapImageSettings Map { get; set; } = new();

    /// <summary>Where <see cref="Save"/> writes; null keeps the settings in memory only (tests).</summary>
    [JsonIgnore]
    public string? FilePath { get; init; }

    /// <summary>Why the file could not be read, when it exists but defaults were used; null otherwise.</summary>
    [JsonIgnore]
    public string? LoadError { get; init; }

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SkyrimSaveExplorer", "settings.json");

    /// <summary>Load from <paramref name="path"/>; a missing or unreadable file gives defaults.</summary>
    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            var loaded = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.AppSettings);
            if (loaded is not null)
            {
                return new AppSettings { SavesFolder = loaded.SavesFolder, DataFolder = loaded.DataFolder, Theme = loaded.Theme, Map = loaded.Map ?? new(), FilePath = path };
            }
        }
        catch (FileNotFoundException)
        {
            // first run: defaults
        }
        catch (DirectoryNotFoundException)
        {
            // first run: defaults
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings { FilePath = path, LoadError = e.Message };
        }

        return new AppSettings { FilePath = path };
    }

    public void Save()
    {
        if (FilePath is null)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJson.Default.AppSettings));
    }
}

/// <summary>A map picture the user chose (none ships with the app) and its alignment on the Map tab.</summary>
public sealed class MapImageSettings
{
    public string? Path { get; set; }

    /// <summary>Width of the picture as a percentage of <see cref="ViewModels.MapImageViewModel.ReferenceWidth"/> (a fixed world area).</summary>
    public double Scale { get; set; } = 100;

    /// <summary>Shift right, as a percentage of <see cref="ViewModels.MapImageViewModel.ReferenceWidth"/>.</summary>
    public double ShiftX { get; set; }

    /// <summary>Shift down (south), as a percentage of <see cref="ViewModels.MapImageViewModel.ReferenceHeight"/>.</summary>
    public double ShiftY { get; set; }

    public double Opacity { get; set; } = 60;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

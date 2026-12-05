using EssExplorer.App.Services;

namespace EssExplorer.App.Tests;

/// <summary>The Data folder on disk.</summary>
public class FolderDataFilesTests
{
    [Fact]
    public void Data_files_are_found_whatever_their_case()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "strings"));
            File.WriteAllBytes(Path.Combine(dir.FullName, "strings", "skyrim_english.strings"), [1, 2]);
            var files = new FolderDataFiles(dir.FullName);

            using (var s = files.Open(@"Strings\Skyrim_English.STRINGS"))
            {
                Assert.Equal(2, s!.Length);
            }

            Assert.Null(files.Open("Skyrim.esm"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(@"..\secret.esp")]
    [InlineData("../secret.esp")]
    [InlineData(@"Strings\..\..\secret.esp")]
    [InlineData(@"C:\secret.esp")]
    [InlineData("/secret.esp")]
    [InlineData(".")]
    [InlineData("")]
    public void A_path_that_would_leave_the_folder_is_not_found(string name)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var data = Directory.CreateDirectory(Path.Combine(dir.FullName, "Data"));
            File.WriteAllBytes(Path.Combine(dir.FullName, "secret.esp"), [1]);
            File.WriteAllBytes(Path.Combine(data.FullName, "secret.esp"), [1, 2]);

            using var s = new FolderDataFiles(data.FullName).Open(name);

            Assert.Null(s);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

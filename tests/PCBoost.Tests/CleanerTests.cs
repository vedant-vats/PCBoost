using System.Diagnostics;
using PCBoost.Core;

namespace PCBoost.Tests;

public sealed class CleanerTests : IDisposable
{
    readonly string _base = Directory.CreateTempSubdirectory("pcboost-test-").FullName;
    readonly string _root;

    public CleanerTests() => _root = Directory.CreateDirectory(Path.Combine(_base, "root")).FullName;
    public void Dispose() => Directory.Delete(_base, true);

    string Write(string relative, int size)
    {
        var path = Path.Combine(_base, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    [Fact]
    public void Empties_the_folder_and_reports_real_bytes()
    {
        Write(@"root\a.tmp", 1000);
        File.SetAttributes(Write(@"root\sub\deep\readonly.tmp", 500), FileAttributes.ReadOnly);
        Assert.Equal(1500, FolderCleaner.Measure(_root));
        Assert.Equal(new FolderResult(1500, 0), FolderCleaner.Empty(_root));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void Skips_files_in_use()
    {
        var busy = Write(@"root\sub\busy.tmp", 700);
        Write(@"root\sub\free.tmp", 300);
        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(new FolderResult(300, 1), FolderCleaner.Empty(_root));
        Assert.True(File.Exists(busy));
    }

    [Fact]
    public void Never_follows_a_junction()
    {
        var outside = Write(@"outside\keep.txt", 400);
        var link = Path.Combine(_root, "link");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(outside)}\"") { CreateNoWindow = true })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(link));
        Assert.Equal(0, FolderCleaner.Measure(_root));
        FolderCleaner.Empty(_root);
        FolderCleaner.Empty(link);
        Assert.True(File.Exists(outside));
        Directory.Delete(link);
    }

    [Theory]
    [InlineData("DerivedDataCache")]
    [InlineData("Prefetch")]
    public void Never_touches_protected_folders(string name)
    {
        var inside = Write($@"root\UnrealEngine\{name}\keep.bin", 100);
        var direct = Write($@"{name}\keep.bin", 100);
        FolderCleaner.Empty(_root);
        FolderCleaner.Empty(Path.GetDirectoryName(direct)!);
        Assert.True(File.Exists(inside));
        Assert.True(File.Exists(direct));
    }

    [Fact]
    public void Clean_list_is_safe()
    {
        var items = Cleaning.Items();
        Assert.All(items.SelectMany(i => i.Folders), f =>
        {
            Assert.True(Path.IsPathFullyQualified(f));
            Assert.False(FolderCleaner.IsProtected(f));
        });
        Assert.All(items, i => Assert.Equal(i.Group == CleanGroup.AskFirst, i.Warning is not null));
    }
}

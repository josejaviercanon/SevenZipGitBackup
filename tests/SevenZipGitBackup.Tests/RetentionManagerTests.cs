using SevenZipGitBackup.PostProcessing;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class RetentionManagerTests
{
    [Fact]
    public void KeepsNewestSetsAndTreatsVolumesAsOneSet()
    {
        using var temp = new TempDirectory();
        var old1 = temp.CreateFile("Projects_20260101_000000.7z.001", "a");
        var old2 = temp.CreateFile("Projects_20260101_000000.7z.002", "b");
        var oldSum = temp.CreateFile("Projects_20260101_000000.sha256", "c");
        var middle = temp.CreateFile("Projects_20260102_000000.7z", "d");
        var middleManifest = temp.CreateFile("Projects_20260102_000000.manifest.txt", "e");
        var newest = temp.CreateFile("Projects_20260103_000000.7z", "f");

        var deleted = RetentionManager.Apply(temp.Path, "Projects", keepLast: 2);

        Assert.Contains(old1, deleted);
        Assert.Contains(old2, deleted);
        Assert.Contains(oldSum, deleted);
        Assert.False(File.Exists(old1));
        Assert.True(File.Exists(middle));
        Assert.True(File.Exists(middleManifest));
        Assert.True(File.Exists(newest));
    }

    [Fact]
    public void KeepsOnlyTheNewestSet()
    {
        using var temp = new TempDirectory();
        temp.CreateFile("Backup_20260101_000000.7z", "a");
        temp.CreateFile("Backup_20260102_000000.7z", "b");

        RetentionManager.Apply(temp.Path, "Backup", keepLast: 1);

        var remaining = Directory.GetFiles(temp.Path).Select(f => Path.GetFileName(f)!).ToArray();
        Assert.Equal(new[] { "Backup_20260102_000000.7z" }, remaining);
    }

    [Fact]
    public void UnrelatedFilesAreIgnored()
    {
        using var temp = new TempDirectory();
        var unrelated = temp.CreateFile("notes.txt", "keep");
        temp.CreateFile("Backup.7z", "a");

        RetentionManager.Apply(temp.Path, "Backup", keepLast: 1);

        Assert.True(File.Exists(unrelated));
    }
}

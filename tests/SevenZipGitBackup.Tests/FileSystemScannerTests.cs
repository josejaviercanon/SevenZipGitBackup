using SevenZipGitBackup.IgnoreEngine;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class FileSystemScannerTests
{
    [Fact]
    public void ScopedGitignoreExcludesOnlyItsOwnSubtree()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateFile("src/keep.txt");
        temp.CreateFile("src/ProjectA/.gitignore", "dist/\n");
        temp.CreateFile("src/ProjectA/dist/generated.js");
        temp.CreateFile("src/ProjectB/dist/keep.js");

        var options = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var result = new FileSystemScanner().Scan(options, CancellationToken.None);
        var paths = result.IncludedRelativePaths.Select(p => p.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("keep.txt", paths);
        Assert.Contains("ProjectB/dist/keep.js", paths);
        Assert.DoesNotContain("ProjectA/dist/generated.js", paths);
    }

    [Fact]
    public void NegatedFileInsideIgnoredDirectoryIsScanned()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateFile("src/.vscode/settings.json", "{}");
        temp.CreateFile("src/.vscode/launch.json", "{}");

        var rootIgnore = temp.CreateFile("root.gitignore", ".vscode/*\n!.vscode/settings.json\n");
        var options = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = rootIgnore,
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var result = new FileSystemScanner().Scan(options, CancellationToken.None);
        var paths = result.IncludedRelativePaths.Select(p => p.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(".vscode/settings.json", paths);
        Assert.DoesNotContain(".vscode/launch.json", paths);
    }

    [Fact]
    public void DestinationInsideSourceIsExcluded()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateFile("src/keep.txt");
        var destination = temp.CreateDirectory("src/backups");
        temp.CreateFile("src/backups/old.7z");

        var options = TestOptions.Create(source, destination) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var result = new FileSystemScanner().Scan(options, CancellationToken.None);

        Assert.Contains("keep.txt", result.IncludedRelativePaths);
        Assert.True(
            !result.IncludedRelativePaths.Any(p => p.Contains("backups", StringComparison.OrdinalIgnoreCase)),
            $"source={options.SourcePath}; dest={options.DestinationDir}; included={string.Join(",", result.IncludedRelativePaths)}");
    }

    [Fact]
    public void EmptyDirectoriesAreRecordedOnlyWhenRequested()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateDirectory("src/empty");
        temp.CreateFile("src/file.txt");

        var baseOptions = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var without = new FileSystemScanner().Scan(baseOptions, CancellationToken.None);
        Assert.DoesNotContain("empty\\", without.IncludedRelativePaths);

        var with = new FileSystemScanner().Scan(baseOptions with { IncludeEmptyDirs = true }, CancellationToken.None);
        Assert.Contains("empty\\", with.IncludedRelativePaths);
    }

    [Fact]
    public void ManifestIsUtf8WithoutBomAndUsesBackslashes()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateFile("src/ünïcode.txt", "hello");
        var options = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var result = new FileSystemScanner().Scan(options, CancellationToken.None);
        var manifest = Path.Combine(temp.Path, "manifest.txt");
        FileSystemScanner.WriteManifest(result, manifest);

        var bytes = File.ReadAllBytes(manifest);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.Contains("ünïcode.txt", File.ReadAllText(manifest));
        Assert.DoesNotContain("/", File.ReadAllText(manifest));
    }

    [Fact]
    public void ReparsePointsAreSkippedByDefault()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        var target = temp.CreateDirectory("target");
        temp.CreateFile("target/reached.txt");
        temp.CreateFile("src/keep.txt");

        var link = Path.Combine(source, "link");
        var exit = RunMklink(link, target);
        if (exit != 0)
        {
            return; // Junction creation not permitted in this environment.
        }

        var options = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var result = new FileSystemScanner().Scan(options, CancellationToken.None);

        Assert.Contains("keep.txt", result.IncludedRelativePaths);
        Assert.DoesNotContain(result.IncludedRelativePaths, p => p.Contains("reached", StringComparison.OrdinalIgnoreCase));
        Assert.True(result.SkippedReparsePointCount >= 0);
    }

    [Fact]
    public void ProgressCallbackReportsFinalTotals()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateFile("src/a.txt", "hello");
        temp.CreateFile("src/sub/b.bin", "world");
        var options = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };
        var updates = new List<ScanProgress>();

        var result = new FileSystemScanner().Scan(
            options,
            CancellationToken.None,
            updates.Add,
            TimeSpan.FromSeconds(10));

        var final = Assert.Single(updates);
        Assert.Equal(2, final.FilesScanned);
        Assert.Equal(10, final.BytesScanned);
        Assert.Equal(2, final.DirectoriesScanned);
        Assert.Equal(result.FileCount, final.FilesScanned);
        Assert.Equal(result.TotalBytes, final.BytesScanned);
    }

    [Fact]
    public void ProgressCallbackReportsIncrementalUpdatesAndThrottles()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateFile("src/a.txt", "a");
        temp.CreateFile("src/b.txt", "bb");
        temp.CreateFile("src/c.txt", "ccc");
        var options = TestOptions.Create(source, temp.CreateDirectory("dest")) with
        {
            RootIgnoreFile = temp.CreateFile("root.gitignore", ""),
            SubfolderIgnoreFile = temp.CreateFile("tier2.gitignore", "")
        };

        var throttled = new List<ScanProgress>();
        new FileSystemScanner().Scan(options, CancellationToken.None, throttled.Add, TimeSpan.FromSeconds(10));
        Assert.Single(throttled);

        var incremental = new List<ScanProgress>();
        new FileSystemScanner().Scan(options, CancellationToken.None, incremental.Add, TimeSpan.Zero);
        Assert.True(incremental.Count > 1);
        Assert.Equal(0, incremental[0].FilesScanned);
        Assert.Equal(3, incremental[^1].FilesScanned);
    }

    private static int RunMklink(string link, string target)
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{link}\" \"{target}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process is null)
            {
                return -1;
            }

            process.WaitForExit(10_000);
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return -1;
        }
    }
}

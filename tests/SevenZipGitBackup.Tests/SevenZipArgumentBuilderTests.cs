using SevenZipGitBackup.Archiving;
using SevenZipGitBackup.Configuration;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class SevenZipArgumentBuilderTests
{
    private const string Secret = "super-secret-value";

    [Fact]
    public void ArchiveArgumentsNeverContainTheSecret()
    {
        var options = CreateOptions();
        var args = SevenZipArgumentBuilder.BuildArchiveArguments(options, @"C:\out\b.7z", @"C:\tmp\manifest.txt");

        Assert.DoesNotContain(args, a => a.Contains(Secret, StringComparison.Ordinal));
        Assert.Contains("-p", args);
        Assert.Contains("-mhe=on", args);
        Assert.Contains("-scsUTF-8", args);
        Assert.Contains("-sccUTF-8", args);
        Assert.Contains(@"-i@C:\tmp\manifest.txt", args);
        Assert.Contains("-v1g", args);
        Assert.Contains(@"C:\out\b.7z", args);
    }

    [Fact]
    public void StorePresetUsesNonSolidMode()
    {
        var options = CreateOptions() with { Preset = CompressionPreset.Store, Level = 0 };
        var args = SevenZipArgumentBuilder.BuildArchiveArguments(options, @"C:\out\b.7z", @"C:\tmp\m.txt");

        Assert.Contains("-mx=0", args);
        Assert.Contains("-ms=off", args);
        Assert.DoesNotContain(args, a => a.StartsWith("-md=", StringComparison.Ordinal));
    }

    [Fact]
    public void VerifyArgumentsDoNotUseBarePasswordSwitch()
    {
        var options = CreateOptions();
        var args = SevenZipArgumentBuilder.BuildVerifyArguments(options, @"C:\out\b.7z");

        Assert.Equal("t", args[0]);
        Assert.DoesNotContain("-p", args);
        Assert.Equal(@"C:\out\b.7z", args[^1]);
    }

    [Fact]
    public void MultipleVolumesPreserveOrder()
    {
        var options = CreateOptions() with { VolumeSizes = ["700m", "4g"] };
        var args = SevenZipArgumentBuilder.BuildArchiveArguments(options, "b.7z", "m.txt");

        Assert.Equal(["-v700m", "-v4g"], args.Where(a => a.StartsWith("-v", StringComparison.Ordinal)));
    }

    private static BackupOptions CreateOptions() => new()
    {
        SourcePath = @"C:\src",
        DestinationDir = @"C:\out",
        ArchivePrefix = "b",
        ArchiveBasePath = @"C:\out\b",
        Encrypt = true,
        HeaderEncryption = true,
        Password = new PasswordSource(PasswordSourceKind.EnvironmentVariable, "PASS"),
        VolumeSizes = ["1g"],
        Preset = CompressionPreset.Balanced,
        Level = 5,
        DictionarySizeMb = 32,
        WordSize = 64,
        SolidBlockSizeMb = 2048,
        Threads = 4
    };
}

using System.Text.RegularExpressions;
using SevenZipGitBackup.Cli;
using SevenZipGitBackup.Configuration;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class OptionsResolverTests
{
    [Fact]
    public void CliOverridesProfileAndDefaults()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        temp.CreateDirectory("dest");
        var profile = new BackupProfile
        {
            SourcePath = source,
            DestinationDir = Path.Combine(temp.Path, "dest"),
            ArchivePrefix = "Profile",
            CompressionPreset = CompressionPreset.Max
        };
        var cli = new BackupCliOverrides
        {
            Prefix = "Cli",
            Preset = "fast"
        };

        var options = new OptionsResolver(new FakeConsole()).Resolve(profile, cli);

        Assert.Equal("Cli", options.ArchivePrefix);
        Assert.Equal(CompressionPreset.Fast, options.Preset);
    }

    [Fact]
    public void DefaultsAreBalancedWhenNothingIsSupplied()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        var dest = temp.CreateDirectory("dest");
        var cli = new BackupCliOverrides { Source = source, Destination = dest, Encrypt = false };

        var options = new OptionsResolver(new FakeConsole()).Resolve(null, cli);

        Assert.Equal(CompressionPreset.Balanced, options.Preset);
        Assert.Equal(CompressionPreset.Balanced, options.Preset);
    }

    [Fact]
    public void InvalidVolumeSizeIsRejected()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = temp.CreateDirectory("dest"),
            Encrypt = false,
            VolumeSizes = ["four-gigs"]
        };

        Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));
    }

    [Fact]
    public void TinyVolumesNeedExplicitOptIn()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = temp.CreateDirectory("dest"),
            Encrypt = false,
            VolumeSizes = ["4k"]
        };

        Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));

        var allowed = cli with { AllowTinyVolumes = true };
        var options = new OptionsResolver(new FakeConsole()).Resolve(null, allowed);
        Assert.Equal(["4k"], options.VolumeSizes);
    }

    [Fact]
    public void EncryptionWithoutPasswordSourceFailsNonInteractively()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = temp.CreateDirectory("dest"),
            Encrypt = true,
            NonInteractive = true
        };

        Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));
    }

    [Fact]
    public void TwoPasswordSourcesAreRejected()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = temp.CreateDirectory("dest"),
            Encrypt = true,
            PasswordEnv = "A",
            PasswordDpapiFile = "b.dpapi"
        };

        Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));
    }

    [Fact]
    public void NonInteractiveMissingSourceFails()
    {
        var cli = new BackupCliOverrides { NonInteractive = true, Encrypt = false };

        Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));
    }

    [Fact]
    public void MissingSourceErrorIncludesPathQuotingGuidance()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = Path.Combine(temp.Path, "missing"),
            Destination = temp.CreateDirectory("dest"),
            NonInteractive = true,
            Encrypt = false
        };

        var ex = Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));

        Assert.Contains(PathInputGuidance.Rule, ex.Message);
    }

    [Fact]
    public void MissingDestinationErrorIncludesPathQuotingGuidance()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = Path.Combine(temp.Path, "missing-dest"),
            NonInteractive = true,
            Encrypt = false
        };

        var ex = Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));

        Assert.Contains(PathInputGuidance.Rule, ex.Message);
    }

    [Theory]
    [InlineData("compact", "_\\d{8}_\\d{6}$")]
    [InlineData("iso", "-\\d{4}-\\d{2}-\\d{2}$")]
    public void SuffixModesProduceExpectedNames(string mode, string pattern)
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = temp.CreateDirectory("dest"),
            Encrypt = false,
            Prefix = "Projects",
            Suffix = mode
        };

        var options = new OptionsResolver(new FakeConsole()).Resolve(null, cli);

        Assert.Matches(
            new Regex("^Projects" + pattern),
            Path.GetFileName(options.ArchiveBasePath));
        Assert.Empty(options.VolumeSizes);
    }

    [Fact]
    public void NativePromptRequiresInteractiveConsole()
    {
        using var temp = new TempDirectory();
        var cli = new BackupCliOverrides
        {
            Source = temp.CreateDirectory("src"),
            Destination = temp.CreateDirectory("dest"),
            Encrypt = true,
            NativePasswordPrompt = true,
            NonInteractive = true
        };

        Assert.Throws<BackupConfigurationException>(() => new OptionsResolver(new FakeConsole()).Resolve(null, cli));
    }

    [Fact]
    public void InteractiveZeroArgumentSetupFillsMissingValues()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        var destination = Path.Combine(temp.Path, "newdest");
        var console = new FakeConsole(
            interactive: true,
            answers: [source, destination, "true", "ultra", "4g", "true", "false"]);

        var options = new OptionsResolver(console).Resolve(null, new BackupCliOverrides { ZeroArguments = true });

        Assert.Equal(Path.GetFullPath(source), options.SourcePath);
        Assert.Equal(CompressionPreset.Ultra, options.Preset);
        Assert.Equal(["4g"], options.VolumeSizes);
        Assert.False(options.Encrypt);
    }

    [Fact]
    public void MemoryGuardClampsAbsurdRequests()
    {
        var plan = MemoryGuard.Apply(dictionarySizeMb: 2_000_000, threads: 64, allowHighMemory: false);

        Assert.True(plan.WasClamped);
        Assert.True(plan.DictionarySizeMb < 2_000_000);
    }

    [Fact]
    public void MemoryGuardOptOutKeepsRequestedValues()
    {
        var plan = MemoryGuard.Apply(dictionarySizeMb: 2_000_000, threads: 64, allowHighMemory: true);

        Assert.False(plan.WasClamped);
        Assert.Equal(2_000_000, plan.DictionarySizeMb);
        Assert.Equal(64, plan.Threads);
    }
}

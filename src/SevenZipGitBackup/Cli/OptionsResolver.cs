using System.Globalization;
using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Cli;

public sealed class OptionsResolver(IInteractiveConsole console)
{
    private static readonly char[] InvalidPrefixCharacters = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public BackupOptions Resolve(BackupProfile? profile, BackupCliOverrides cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        WarnZeroArgumentQuickSetup(profile, cli);

        var source = FirstNonEmpty(cli.Source, profile?.SourcePath);
        var destination = FirstNonEmpty(cli.Destination, profile?.DestinationDir);

        if (string.IsNullOrWhiteSpace(source))
        {
            source = AskRequired("Source folder or drive root (e.g., D:\\ or C:\\Projects): ");
        }

        if (string.IsNullOrWhiteSpace(destination))
        {
            destination = AskRequired("Destination backup folder: ");
        }

        if (!Directory.Exists(source))
        {
            throw new BackupConfigurationException(
                $"Source directory does not exist: {source}. {PathInputGuidance.Rule}");
        }

        source = Path.GetFullPath(source);
        destination = Path.GetFullPath(destination);

        if (!Directory.Exists(destination))
        {
            if (cli.DryRun)
            {
                // Dry runs must not touch the destination.
            }
            else if (console.IsInteractive && !cli.NonInteractive)
            {
                if (!console.Confirm($"Destination '{destination}' does not exist. Create it? [Y/n]: ", defaultValue: true))
                {
                    throw new BackupConfigurationException("Destination directory was not created.");
                }

                Directory.CreateDirectory(destination);
            }
            else
            {
                throw new BackupConfigurationException(
                    $"Destination directory does not exist: {destination}. {PathInputGuidance.Rule}");
            }
        }

        if (string.Equals(
                Path.TrimEndingDirectorySeparator(source),
                Path.TrimEndingDirectorySeparator(destination),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new BackupConfigurationException("Destination directory must differ from the source directory.");
        }

        var prefix = FirstNonEmpty(cli.Prefix, profile?.ArchivePrefix)
            ?? new DirectoryInfo(source).Name;

        prefix = prefix.Trim();
        if (prefix.Length == 0)
        {
            throw new BackupConfigurationException("Archive prefix cannot be empty.");
        }

        if (prefix.IndexOfAny(InvalidPrefixCharacters) >= 0)
        {
            throw new BackupConfigurationException($"Archive prefix contains invalid file-name characters: {prefix}");
        }

        if (ShouldRunQuickSetup(profile, cli))
        {
            var presetAnswer = console.ReadLine("Compression preset (store/fast/balanced/max/ultra) [balanced]: ");
            if (!string.IsNullOrWhiteSpace(presetAnswer))
            {
                cli = cli with { Preset = presetAnswer.Trim() };
            }

            var volumeAnswer = console.ReadLine("Split volume size (blank = single archive, e.g. 4g): ");
            if (!string.IsNullOrWhiteSpace(volumeAnswer))
            {
                cli = cli with { VolumeSizes = [volumeAnswer.Trim()] };
            }

            var verifyAnswer = console.Confirm("Post-backup verification? [Y/n]: ", defaultValue: true);
            cli = cli with { Verify = verifyAnswer };

            var encryptAnswer = console.Confirm(
                "Encrypt archive with AES-256 + encrypted filenames (-mhe=on)? [Y/n]: ",
                defaultValue: true);
            cli = cli with { Encrypt = encryptAnswer };
        }

        var allowTinyVolumes = cli.AllowTinyVolumes ?? profile?.AllowTinyVolumes ?? false;
        var volumeTokens = cli.VolumeSizes.Count > 0
            ? cli.VolumeSizes
            : profile?.VolumeSizes ?? [];
        var volumes = VolumeSizeParser.ParseMany(volumeTokens, allowTinyVolumes);

        var preset = ResolvePreset(cli.Preset ?? profile?.CompressionPreset?.ToString());
        var parameterDefaults = CompressionPresets.For(preset);
        var level = cli.Level ?? profile?.Level ?? parameterDefaults.Level;
        var dictionary = cli.DictionarySizeMb ?? profile?.DictionarySizeMb ?? parameterDefaults.DictionarySizeMb;
        var wordSize = cli.WordSize ?? profile?.WordSize ?? parameterDefaults.FastBytes;
        var solid = cli.SolidBlockSizeMb ?? profile?.SolidBlockSizeMb ?? parameterDefaults.SolidBlockSizeMb;
        var threads = cli.Threads ?? profile?.Threads ?? Environment.ProcessorCount;

        if (level is < 0 or > 9)
        {
            throw new BackupConfigurationException("Compression level must be between 0 and 9.");
        }

        if (dictionary < 0 || wordSize < 0 || solid < 0)
        {
            throw new BackupConfigurationException("Dictionary, word and solid block sizes cannot be negative.");
        }

        if (threads < 1)
        {
            throw new BackupConfigurationException("Thread count must be at least 1.");
        }

        var passwordHint = !string.IsNullOrWhiteSpace(cli.PasswordEnv)
            || !string.IsNullOrWhiteSpace(cli.PasswordDpapiFile)
            || cli.NativePasswordPrompt
            || !string.IsNullOrWhiteSpace(profile?.PasswordEnv)
            || !string.IsNullOrWhiteSpace(profile?.PasswordDpapiFile);

        var encrypt = cli.Encrypt ?? profile?.Encrypt ?? passwordHint;
        var headerEncryption = cli.HeaderEncryption ?? profile?.HeaderEncryption ?? true;
        if (!encrypt)
        {
            headerEncryption = false;
        }

        var passwordSource = ResolvePasswordSource(cli, profile, encrypt);
        var suffixMode = ResolveSuffix(cli.Suffix, profile?.ArchiveSuffix);

        var rootIgnore = ResolveIgnoreFile(
            FirstNonEmpty(cli.RootIgnoreFile, profile?.RootIgnoreFile),
            "backup-ignore-folders-root.gitignore");
        var subfolderIgnore = ResolveIgnoreFile(
            FirstNonEmpty(cli.SubfolderIgnoreFile, profile?.SubfolderIgnoreFile),
            "backup-ignore-inside-subfolders.gitignore");

        var keepLast = cli.KeepLast ?? profile?.KeepLast;
        if (keepLast is < 1)
        {
            throw new BackupConfigurationException("--keep-last must be at least 1.");
        }

        var tempDir = FirstNonEmpty(cli.TempDir, profile?.TempDir);
        if (!string.IsNullOrWhiteSpace(tempDir))
        {
            tempDir = Path.GetFullPath(tempDir);
            if (!Directory.Exists(tempDir))
            {
                if (cli.DryRun)
                {
                    // Do not create directories during a dry run.
                }
                else
                {
                    Directory.CreateDirectory(tempDir);
                }
            }
        }

        var suffix = ResolveSuffixText(suffixMode, DateTime.Now);
        var archiveBase = Path.Combine(destination, prefix + suffix);

        return new BackupOptions
        {
            SourcePath = source,
            DestinationDir = destination,
            ArchivePrefix = prefix,
            ArchiveBasePath = archiveBase,
            Preset = preset,
            Level = level,
            DictionarySizeMb = dictionary,
            WordSize = wordSize,
            SolidBlockSizeMb = solid,
            Threads = threads,
            VolumeSizes = volumes.Select(v => v.Token).ToArray(),
            Encrypt = encrypt,
            HeaderEncryption = headerEncryption,
            Password = passwordSource,
            RootIgnoreFile = rootIgnore,
            SubfolderIgnoreFile = subfolderIgnore,
            RootGitignoreStandardMode = cli.RootGitignoreStandardMode ?? profile?.RootGitignoreStandardMode ?? false,
            ScanSubfolderGitignores = cli.ScanSubfolderGitignores ?? profile?.ScanSubfolderGitignores ?? true,
            SubfolderGitignoreAllRules = cli.SubfolderGitignoreAllRules ?? profile?.SubfolderGitignoreAllRules ?? false,
            Verify = cli.Verify ?? profile?.Verify ?? true,
            GenerateChecksum = cli.Checksum ?? profile?.GenerateChecksum ?? true,
            KeepLast = keepLast,
            SaveManifest = cli.SaveManifest ?? profile?.SaveManifest ?? false,
            Priority = cli.Priority ?? profile?.ProcessPriority ?? ProcessPriority.BelowNormal,
            PreserveTimestamps = cli.PreserveTimestamps ?? profile?.PreserveTimestamps ?? true,
            LockedFiles = cli.LockedFiles ?? profile?.LockedFiles ?? true,
            IncludeSystemFiles = cli.IncludeSystemFiles ?? profile?.IncludeSystemFiles ?? false,
            FollowSymlinks = cli.FollowSymlinks ?? profile?.FollowSymlinks ?? false,
            IncludeEmptyDirs = cli.IncludeEmptyDirs ?? profile?.IncludeEmptyDirs ?? false,
            AllowTinyVolumes = allowTinyVolumes,
            AllowHighMemory = cli.AllowHighMemory ?? profile?.AllowHighMemory ?? false,
            ArchiveSuffix = suffixMode,
            TempDir = tempDir,
            SevenZipPath = FirstNonEmpty(cli.SevenZipPath, profile?.SevenZipPath),
            DryRun = cli.DryRun,
            FailOnWarning = cli.FailOnWarning,
            NonInteractive = cli.NonInteractive,
            Verbose = cli.Verbose
        };
    }

    private bool ShouldRunQuickSetup(BackupProfile? profile, BackupCliOverrides cli)
        => cli.ZeroArguments && profile is null && console.IsInteractive && !cli.NonInteractive;

    private void WarnZeroArgumentQuickSetup(BackupProfile? profile, BackupCliOverrides cli)
    {
        if (!cli.ZeroArguments || profile is not null || !console.IsInteractive || cli.NonInteractive)
        {
            return;
        }

        Console.Out.WriteLine("No arguments supplied. Guided setup will ask only for what is missing.");
    }

    private string AskRequired(string prompt)
    {
        if (!console.IsInteractive || console.IsInputRedirectedSafe())
        {
            throw new BackupConfigurationException(
                $"Missing required parameter. Run interactively or supply the equivalent flag for prompt: {prompt}");
        }

        while (true)
        {
            var answer = console.ReadLine(prompt)?.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(answer))
            {
                return answer;
            }

            Console.Out.WriteLine("A value is required.");
        }
    }

    private PasswordSource ResolvePasswordSource(BackupCliOverrides cli, BackupProfile? profile, bool encrypt)
    {
        if (!encrypt)
        {
            return PasswordSource.None;
        }

        if (cli.NativePasswordPrompt)
        {
            if (Console.IsInputRedirected || cli.NonInteractive)
            {
                throw new BackupConfigurationException("--native-password-prompt requires an interactive console.");
            }

            return new PasswordSource(PasswordSourceKind.NativePrompt);
        }

        var envName = FirstNonEmpty(cli.PasswordEnv, profile?.PasswordEnv);
        var dpapiPath = FirstNonEmpty(cli.PasswordDpapiFile, profile?.PasswordDpapiFile);

        if (!string.IsNullOrWhiteSpace(envName) && !string.IsNullOrWhiteSpace(dpapiPath))
        {
            throw new BackupConfigurationException("Specify only one password source: --password-env or --password-dpapi-file.");
        }

        if (!string.IsNullOrWhiteSpace(envName))
        {
            return new PasswordSource(PasswordSourceKind.EnvironmentVariable, envName);
        }

        if (!string.IsNullOrWhiteSpace(dpapiPath))
        {
            return new PasswordSource(PasswordSourceKind.DpapiFile, Path.GetFullPath(dpapiPath));
        }

        if (console.IsInteractive && !cli.NonInteractive)
        {
            return new PasswordSource(PasswordSourceKind.InteractivePrompt);
        }

        throw new BackupConfigurationException(
            "Encryption is enabled but no password source was supplied. Use --password-env, --password-dpapi-file, or run interactively.");
    }

    private static CompressionPreset ResolvePreset(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return CompressionPreset.Balanced;
        }

        if (!CompressionPresets.TryParse(value, out var preset))
        {
            throw new BackupConfigurationException(
                $"Unknown compression preset '{value}'. Valid values: store, fast, balanced, max, ultra.");
        }

        return preset;
    }

    private static ArchiveSuffixMode ResolveSuffix(string? value, ArchiveSuffixMode? profileValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return profileValue ?? ArchiveSuffixMode.None;
        }

        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return ArchiveSuffixMode.None;
        }

        if (value.Equals("compact", StringComparison.OrdinalIgnoreCase))
        {
            return ArchiveSuffixMode.Compact;
        }

        if (value.Equals("iso", StringComparison.OrdinalIgnoreCase))
        {
            return ArchiveSuffixMode.Iso;
        }

        throw new BackupConfigurationException($"Unknown suffix mode '{value}'. Valid values: none, compact, iso.");
    }

    public static string ResolveSuffixText(ArchiveSuffixMode mode, DateTime timestamp) => mode switch
    {
        ArchiveSuffixMode.Compact => "_" + timestamp.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture),
        ArchiveSuffixMode.Iso => "-" + timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => string.Empty
    };

    private static string ResolveIgnoreFile(string? value, string defaultFileName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Path.Combine(AppContext.BaseDirectory, defaultFileName);
        }

        if (Path.IsPathRooted(value) || File.Exists(value))
        {
            return Path.GetFullPath(value);
        }

        var candidate = Path.Combine(AppContext.BaseDirectory, value);
        return File.Exists(candidate) ? candidate : Path.GetFullPath(value);
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}

internal static class InteractiveConsoleExtensions
{
    // Kept separate so tests can substitute IInteractiveConsole without Console state.
    public static bool IsInputRedirectedSafe(this IInteractiveConsole console)
        => !console.IsInteractive;
}

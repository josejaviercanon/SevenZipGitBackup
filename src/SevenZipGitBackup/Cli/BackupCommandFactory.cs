using System.CommandLine;
using System.Text.Json;
using SevenZipGitBackup.Archiving;
using SevenZipGitBackup.Configuration;
using SevenZipGitBackup.PostProcessing;
using SevenZipGitBackup.Security;

namespace SevenZipGitBackup.Cli;

public static class BackupCommandFactory
{
    public static RootCommand Create(IInteractiveConsole? console = null)
    {
        var interactive = console ?? new InteractivePrompter();
        var root = new RootCommand(
            "Create encrypted, split-volume 7-Zip backups that honour .gitignore rules.");
        AddBackupOptions(root, interactive);

        var backup = new Command("backup", "Run a backup (same options as the default command).");
        AddBackupOptions(backup, interactive);
        root.Subcommands.Add(backup);

        root.Subcommands.Add(CreateProtectPasswordCommand(interactive));
        root.Subcommands.Add(CreateVerifyCommand(interactive));
        return root;
    }

    private static void AddBackupOptions(Command command, IInteractiveConsole console)
    {
        var options = new BackupOptionSet();
        options.AddTo(command);
        command.SetAction((parseResult, cancellationToken) =>
            HandleBackupAsync(parseResult, options, console, cancellationToken));
    }

    private static async Task<int> HandleBackupAsync(
        ParseResult parseResult,
        BackupOptionSet options,
        IInteractiveConsole console,
        CancellationToken cancellationToken)
    {
        try
        {
            var profilePath = parseResult.GetValue(options.ProfilePath);
            var profile = LoadProfile(profilePath);
            var overrides = options.Read(parseResult);
            var resolved = new OptionsResolver(console).Resolve(profile, overrides);
            return await new BackupRunner(console).RunAsync(resolved, cancellationToken).ConfigureAwait(false);
        }
        catch (BackupConfigurationException ex)
        {
            Console.Error.WriteLine("Configuration error: " + ex.Message);
            return ExitCodes.InvalidConfiguration;
        }
        catch (JsonException ex)
        {
            Console.Error.WriteLine("Configuration error: invalid JSON profile: " + ex.Message);
            return ExitCodes.InvalidConfiguration;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine("Configuration error: " + ex.Message);
            return ExitCodes.InvalidConfiguration;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine("Configuration error: " + ex.Message);
            return ExitCodes.InvalidConfiguration;
        }
    }

    private static BackupProfile? LoadProfile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new BackupConfigurationException($"Profile file not found: {full}");
        }

        var json = File.ReadAllText(full);
        return JsonSerializer.Deserialize(json, BackupJsonContext.Default.BackupProfile);
    }

    private static Command CreateProtectPasswordCommand(IInteractiveConsole console)
    {
        var output = new Option<string>("--output", "-o")
        {
            Description = "Path of the DPAPI-encrypted password file to write.",
            Required = true
        };

        var command = new Command("protect-password", "Encrypt a password with Windows DPAPI for the current user.");
        command.Options.Add(output);
        command.SetAction((ParseResult parseResult, CancellationToken cancellationToken) =>
        {
            _ = cancellationToken;
            var path = parseResult.GetValue(output);
            if (string.IsNullOrWhiteSpace(path))
            {
                Console.Error.WriteLine("Configuration error: --output is required.");
                return Task.FromResult(ExitCodes.InvalidConfiguration);
            }

            if (!console.IsInteractive)
            {
                Console.Error.WriteLine("Configuration error: protect-password requires an interactive console.");
                return Task.FromResult(ExitCodes.InvalidConfiguration);
            }

            var first = console.ReadSecret("Enter password to protect: ");
            if (string.IsNullOrEmpty(first))
            {
                Console.Error.WriteLine("Configuration error: password cannot be empty.");
                return Task.FromResult(ExitCodes.InvalidConfiguration);
            }

            var second = console.ReadSecret("Confirm password: ");
            if (!string.Equals(first, second, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Configuration error: passwords do not match.");
                return Task.FromResult(ExitCodes.InvalidConfiguration);
            }

            using var secret = SecretBuffer.FromString(first);
            DpapiSecretStore.ProtectFile(path, secret);
            Console.Out.WriteLine("Protected password written to " + Path.GetFullPath(path));
            return Task.FromResult(ExitCodes.Success);
        });

        return command;
    }

    private static Command CreateVerifyCommand(IInteractiveConsole console)
    {
        var archive = new Option<string>("--archive", "-a")
        {
            Description = "Archive (.7z or .7z.001) to verify.",
            Required = true
        };
        var passwordEnv = new Option<string?>("--password-env") { Description = "Environment variable holding the password." };
        var passwordDpapi = new Option<string?>("--password-dpapi-file") { Description = "DPAPI-encrypted password file." };
        var nativePrompt = new Option<bool>("--native-password-prompt") { Description = "Let 7-Zip prompt on the console." };
        var sevenZipPath = new Option<string?>("--sevenzip-path") { Description = "Explicit path to 7z.exe." };
        var verbose = new Option<bool>("--verbose") { Description = "Print extra diagnostics." };

        var command = new Command("verify", "Verify an existing archive, and its .sha256 manifest when present.");
        command.Options.Add(archive);
        command.Options.Add(passwordEnv);
        command.Options.Add(passwordDpapi);
        command.Options.Add(nativePrompt);
        command.Options.Add(sevenZipPath);
        command.Options.Add(verbose);

        command.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
        {
            var archivePath = parseResult.GetValue(archive);
            if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            {
                Console.Error.WriteLine("Configuration error: archive not found: " + archivePath);
                return ExitCodes.InvalidConfiguration;
            }

            var env = parseResult.GetValue(passwordEnv);
            var dpapi = parseResult.GetValue(passwordDpapi);
            var native = parseResult.GetValue(nativePrompt);
            if (env is not null && dpapi is not null)
            {
                Console.Error.WriteLine("Configuration error: specify only one password source.");
                return ExitCodes.InvalidConfiguration;
            }

            var source = native
                ? new PasswordSource(PasswordSourceKind.NativePrompt)
                : env is not null
                    ? new PasswordSource(PasswordSourceKind.EnvironmentVariable, env)
                    : dpapi is not null
                        ? new PasswordSource(PasswordSourceKind.DpapiFile, Path.GetFullPath(dpapi))
                        : PasswordSource.None;

            var fullArchive = Path.GetFullPath(archivePath);
            var directory = Path.GetDirectoryName(fullArchive) ?? Environment.CurrentDirectory;
            var basePath = ArchiveNaming.BasePathForArchive(fullArchive);

            var options = new BackupOptions
            {
                SourcePath = directory,
                DestinationDir = directory,
                ArchivePrefix = Path.GetFileName(basePath),
                ArchiveBasePath = basePath,
                Encrypt = source.Kind != PasswordSourceKind.None,
                Password = source,
                Verify = true,
                GenerateChecksum = false,
                SevenZipPath = parseResult.GetValue(sevenZipPath),
                Verbose = parseResult.GetValue(verbose)
            };

            try
            {
                if (File.Exists(basePath + ".sha256") && !ChecksumGenerator.Verify(basePath, out var checksumError))
                {
                    Console.Error.WriteLine(checksumError);
                    return ExitCodes.VerificationFailed;
                }

                var resolvedPassword = await new PasswordProvider(console)
                    .ResolveAsync(source, cancellationToken)
                    .ConfigureAwait(false);
                using (resolvedPassword.Secret)
                {
                    var location = SevenZipLocator.Locate(options.SevenZipPath);
                    var verifier = new ArchiveVerifier(new SevenZipProcessRunner());
                    var result = await verifier.VerifyAsync(
                        options,
                        location.ExecutablePath,
                        fullArchive,
                        resolvedPassword,
                        cancellationToken).ConfigureAwait(false);

                    Console.Out.WriteLine(result.Details);
                    return result.Success ? ExitCodes.Success : ExitCodes.VerificationFailed;
                }
            }
            catch (BackupConfigurationException ex)
            {
                Console.Error.WriteLine("Configuration error: " + ex.Message);
                return ExitCodes.InvalidConfiguration;
            }
            catch (DependencyNotFoundException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return ExitCodes.DependencyNotFound;
            }
            catch (OperationCanceledException)
            {
                return ExitCodes.CancelledByUser;
            }
        });

        return command;
    }

    private sealed class BackupOptionSet
    {
        public Option<string?> Source { get; } = new("--source", "-s")
        {
            Description = "Source folder or drive root. " + PathInputGuidance.Rule
        };
        public Option<string?> Destination { get; } = new("--destination", "-d")
        {
            Description = "Destination backup folder. " + PathInputGuidance.Rule
        };
        public Option<string?> Prefix { get; } = new("--prefix") { Description = "Archive file name prefix." };
        public Option<string?> Preset { get; } = new("--preset") { Description = "Compression preset: store, fast, balanced, max, ultra." };
        public Option<string[]> VolumeSizes { get; } = new("--volume-size", "-v")
        {
            Description = "Split volume size, for example 700m or 4g. Repeat for multiple sizes.",
            AllowMultipleArgumentsPerToken = true
        };
        public Option<int?> Level { get; } = new("--level") { Description = "LZMA compression level 0-9." };
        public Option<int?> DictionarySize { get; } = new("--dict-size") { Description = "LZMA2 dictionary size in MB." };
        public Option<int?> WordSize { get; } = new("--word-size") { Description = "LZMA2 fast bytes." };
        public Option<int?> SolidSize { get; } = new("--solid-size") { Description = "Solid block size in MB." };
        public Option<int?> Threads { get; } = new("--threads") { Description = "7-Zip thread count (-mmt)." };

        public Option<bool> Encrypt { get; } = new("--encrypt") { Description = "Enable AES-256 encryption." };
        public Option<bool> NoEncrypt { get; } = new("--no-encrypt") { Description = "Disable encryption." };
        public Option<bool> NoHeaderEncryption { get; } = new("--no-header-encryption") { Description = "Do not encrypt archive headers." };
        public Option<string?> PasswordEnv { get; } = new("--password-env") { Description = "Environment variable holding the password." };
        public Option<string?> PasswordDpapi { get; } = new("--password-dpapi-file") { Description = "DPAPI-encrypted password file." };
        public Option<bool> NativePasswordPrompt { get; } = new("--native-password-prompt") { Description = "Let 7-Zip read the password directly from the console." };

        public Option<string?> RootIgnoreFile { get; } = new("--root-ignore-file") { Description = "Tier 1 root ignore file." };
        public Option<string?> SubfolderIgnoreFile { get; } = new("--subfolder-ignore-file") { Description = "Tier 2 recursive ignore file." };
        public Option<bool> RootStandardMode { get; } = new("--root-gitignore-standard-mode") { Description = "Use standard git semantics for the root ignore file." };
        public Option<bool> NoSubfolderGitignores { get; } = new("--no-subfolder-gitignores") { Description = "Disable per-folder .gitignore files." };
        public Option<bool> SubfolderAllRules { get; } = new("--subfolder-gitignore-all-rules") { Description = "Apply every per-folder rule to files as well as directories." };

        public Option<bool> Verify { get; } = new("--verify") { Description = "Verify the archive after creation (default)." };
        public Option<bool> NoVerify { get; } = new("--no-verify") { Description = "Skip post-backup verification." };
        public Option<bool> Checksum { get; } = new("--checksum") { Description = "Write a SHA-256 manifest (default)." };
        public Option<bool> NoChecksum { get; } = new("--no-checksum") { Description = "Skip the SHA-256 manifest." };
        public Option<int?> KeepLast { get; } = new("--keep-last") { Description = "Keep only the newest N backup sets." };
        public Option<bool> SaveManifest { get; } = new("--save-manifest") { Description = "Copy the inclusion manifest next to the archive." };
        public Option<string?> Priority { get; } = new("--priority") { Description = "Process priority: Idle, BelowNormal, Normal, High." };
        public Option<bool> NoTimestamps { get; } = new("--no-preserve-timestamps") { Description = "Do not store NTFS timestamps." };
        public Option<bool> NoLockedFiles { get; } = new("--no-locked-files") { Description = "Do not pass -ssw for files open for writing." };

        public Option<bool> IncludeSystemFiles { get; } = new("--include-system-files") { Description = "Include drive-root system artifacts." };
        public Option<bool> FollowSymlinks { get; } = new("--follow-symlinks") { Description = "Follow directory reparse points with cycle detection." };
        public Option<bool> IncludeEmptyDirs { get; } = new("--include-empty-dirs") { Description = "Record empty, non-ignored directories." };
        public Option<bool> AllowTinyVolumes { get; } = new("--allow-tiny-volumes") { Description = "Allow volumes smaller than 1 MB." };
        public Option<bool> AllowHighMemory { get; } = new("--allow-high-memory") { Description = "Skip the LZMA2 memory guardrail." };
        public Option<string?> Suffix { get; } = new("--suffix") { Description = "Archive name suffix: none (default, overwrites), compact, iso." };

        public Option<string?> TempDir { get; } = new("--temp-dir") { Description = "7-Zip working directory (-w)." };
        public Option<string?> SevenZipPath { get; } = new("--sevenzip-path") { Description = "Explicit path to 7z.exe." };
        public Option<string?> ProfilePath { get; } = new("--profile") { Description = "JSON profile with reusable settings." };
        public Option<bool> DryRun { get; } = new("--dry-run") { Description = "Scan and print the 7-Zip command without creating an archive." };
        public Option<bool> FailOnWarning { get; } = new("--fail-on-warning") { Description = "Return exit code 1 when warnings occur." };
        public Option<bool> NonInteractive { get; } = new("--non-interactive") { Description = "Never prompt; fail when a required value is missing." };
        public Option<bool> Verbose { get; } = new("--verbose") { Description = "Print extra diagnostics." };

        public void AddTo(Command command)
        {
            foreach (var option in new Option[]
                     {
                         Source, Destination, Prefix, Preset, VolumeSizes, Level, DictionarySize, WordSize,
                         SolidSize, Threads, Encrypt, NoEncrypt, NoHeaderEncryption, PasswordEnv,
                         PasswordDpapi, NativePasswordPrompt, RootIgnoreFile, SubfolderIgnoreFile,
                         RootStandardMode, NoSubfolderGitignores, SubfolderAllRules, Verify, NoVerify,
                         Checksum, NoChecksum, KeepLast, SaveManifest, Priority, NoTimestamps,
                         NoLockedFiles, IncludeSystemFiles, FollowSymlinks, IncludeEmptyDirs,
                         AllowTinyVolumes, AllowHighMemory, Suffix, TempDir, SevenZipPath, ProfilePath,
                         DryRun, FailOnWarning, NonInteractive, Verbose
                     })
            {
                command.Options.Add(option);
            }
        }

        public BackupCliOverrides Read(ParseResult result) => new()
        {
            Source = result.GetValue(Source),
            Destination = result.GetValue(Destination),
            Prefix = result.GetValue(Prefix),
            Preset = result.GetValue(Preset),
            VolumeSizes = result.GetValue(VolumeSizes) ?? [],
            Level = result.GetValue(Level),
            DictionarySizeMb = result.GetValue(DictionarySize),
            WordSize = result.GetValue(WordSize),
            SolidBlockSizeMb = result.GetValue(SolidSize),
            Threads = result.GetValue(Threads),
            Encrypt = result.GetValue(NoEncrypt) ? false : result.GetValue(Encrypt) ? true : null,
            HeaderEncryption = result.GetValue(NoHeaderEncryption) ? false : null,
            PasswordEnv = result.GetValue(PasswordEnv),
            PasswordDpapiFile = result.GetValue(PasswordDpapi),
            NativePasswordPrompt = result.GetValue(NativePasswordPrompt),
            RootIgnoreFile = result.GetValue(RootIgnoreFile),
            SubfolderIgnoreFile = result.GetValue(SubfolderIgnoreFile),
            RootGitignoreStandardMode = result.GetValue(RootStandardMode) ? true : null,
            ScanSubfolderGitignores = result.GetValue(NoSubfolderGitignores) ? false : null,
            SubfolderGitignoreAllRules = result.GetValue(SubfolderAllRules) ? true : null,
            Verify = result.GetValue(NoVerify) ? false : result.GetValue(Verify) ? true : null,
            Checksum = result.GetValue(NoChecksum) ? false : result.GetValue(Checksum) ? true : null,
            KeepLast = result.GetValue(KeepLast),
            SaveManifest = result.GetValue(SaveManifest) ? true : null,
            Priority = ParsePriority(result.GetValue(Priority)),
            PreserveTimestamps = result.GetValue(NoTimestamps) ? false : null,
            LockedFiles = result.GetValue(NoLockedFiles) ? false : null,
            IncludeSystemFiles = result.GetValue(IncludeSystemFiles) ? true : null,
            FollowSymlinks = result.GetValue(FollowSymlinks) ? true : null,
            IncludeEmptyDirs = result.GetValue(IncludeEmptyDirs) ? true : null,
            AllowTinyVolumes = result.GetValue(AllowTinyVolumes) ? true : null,
            AllowHighMemory = result.GetValue(AllowHighMemory) ? true : null,
            Suffix = result.GetValue(Suffix),
            TempDir = result.GetValue(TempDir),
            SevenZipPath = result.GetValue(SevenZipPath),
            DryRun = result.GetValue(DryRun),
            FailOnWarning = result.GetValue(FailOnWarning),
            NonInteractive = result.GetValue(NonInteractive),
            Verbose = result.GetValue(Verbose),
            ZeroArguments = result.Tokens.Count == 0
        };

        private static ProcessPriority? ParsePriority(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            return Enum.TryParse<ProcessPriority>(value, ignoreCase: true, out var priority)
                ? priority
                : throw new BackupConfigurationException(
                    $"Unknown priority '{value}'. Valid values: Idle, BelowNormal, Normal, High.");
        }
    }
}

using SevenZipGitBackup.Archiving;
using SevenZipGitBackup.Cli;
using SevenZipGitBackup.Configuration;
using SevenZipGitBackup.IgnoreEngine;
using SevenZipGitBackup.PostProcessing;
using SevenZipGitBackup.Security;

namespace SevenZipGitBackup.Cli;

public sealed class BackupRunner(IInteractiveConsole console)
{
    public async Task<int> RunAsync(BackupOptions options, CancellationToken cancellationToken)
    {
        ResolvedPassword? password = null;
        string? manifestPath = null;
        var cleaner = new ArtifactCleaner(options.ArchiveBasePath);
        var encounteredWarnings = false;

        try
        {
            if (console.IsInteractive)
            {
                Console.Out.WriteLine("Equivalent non-interactive command:");
                Console.Out.WriteLine("  " + CliCommandFormatter.Format(options));
                Console.Out.WriteLine();
            }

            if (!options.DryRun)
            {
                password = await new PasswordProvider(console)
                    .ResolveAsync(options.Password, cancellationToken)
                    .ConfigureAwait(false);
                if (options.Verbose)
                {
                    Console.Out.WriteLine($"Password source: {options.Password.Kind}, length={password.Secret?.Length ?? 0}");
                }
            }

            var location = SevenZipLocator.Locate(options.SevenZipPath);
            if (options.Verbose)
            {
                Console.Out.WriteLine($"Using 7-Zip {location.Version}: {location.ExecutablePath}");
            }

            var memoryPlan = MemoryGuard.Apply(options.DictionarySizeMb, options.Threads, options.AllowHighMemory);
            if (memoryPlan.Notice is not null)
            {
                Console.Error.WriteLine("Memory guard: " + memoryPlan.Notice);
                encounteredWarnings = true;
                options = options with
                {
                    Threads = memoryPlan.Threads,
                    DictionarySizeMb = memoryPlan.DictionarySizeMb
                };
            }

            cleaner.Snapshot();
            var overwriteExisting = options.ArchiveSuffix == ArchiveSuffixMode.None && cleaner.HasExistingSet();
            if (overwriteExisting)
            {
                Console.Error.WriteLine(
                    $"Warning: existing backup set '{options.ArchiveFileName}' will be overwritten.");
                encounteredWarnings = true;
            }

            ScanResult scan;
            using (var scanStatus = StartStatus("Scanning source..."))
            {
                scan = new FileSystemScanner().Scan(
                    options,
                    cancellationToken,
                    progress => scanStatus?.UpdateScanProgress(progress));
            }

            foreach (var warning in scan.Warnings)
            {
                Console.Error.WriteLine("Warning: " + warning);
            }

            PrintScanSummary(options, scan);
            if (scan.FileCount == 0)
            {
                Console.Error.WriteLine("Nothing to archive: the ignore engine excluded every file.");
                return ExitCodes.EmptyBackupSet;
            }

            if (overwriteExisting && !options.DryRun)
            {
                cleaner.DeleteExistingSet();
            }

            manifestPath = FileSystemScanner.WriteManifest(scan);
            var arguments = SevenZipArgumentBuilder.BuildArchiveArguments(options, options.ArchiveBasePath + ".7z", manifestPath);

            if (options.DryRun)
            {
                Console.Out.WriteLine();
                Console.Out.WriteLine("Dry run: no archive will be created.");
                Console.Out.WriteLine("7z command:");
                Console.Out.WriteLine("  " + SevenZipArgumentBuilder.DescribeRedacted(arguments));
                return ExitCodes.Success;
            }

            var runner = new SevenZipProcessRunner();
            ProcessOutcome outcome;
            if (password?.NativePrompt == true)
            {
                Console.Out.WriteLine("7-Zip will now prompt for the archive password.");
                outcome = await runner.RunAsync(
                    location.ExecutablePath,
                    arguments,
                    options.SourcePath,
                    password.Secret,
                    nativePasswordPrompt: true,
                    verifyMode: false,
                    cancellationToken,
                    priority: options.Priority).ConfigureAwait(false);
            }
            else
            {
                using var archiveStatus = StartStatus(
                    options.Encrypt ? "Creating encrypted archive..." : "Creating archive...");
                outcome = await runner.RunAsync(
                    location.ExecutablePath,
                    arguments,
                    options.SourcePath,
                    password?.Secret,
                    nativePasswordPrompt: false,
                    verifyMode: false,
                    cancellationToken,
                    priority: options.Priority).ConfigureAwait(false);
            }

            if (options.Verbose)
            {
                Console.Out.WriteLine($"7-Zip archive outcome: exit={outcome.ExitCode}, prompts={outcome.PromptsAnswered}");
            }

            if (outcome.WasCancelled || outcome.ExitCode == 255)
            {
                if (options.Verbose)
                {
                    Console.Error.WriteLine($"7-Zip outcome: exit={outcome.ExitCode}, cancelled={outcome.WasCancelled}, prompts={outcome.PromptsAnswered}");
                }

                RollBack(cleaner, manifestPath);
                return ExitCodes.CancelledByUser;
            }

            if (outcome.ExitCode is 2 or 7 or 8 || outcome.ExitCode < 0)
            {
                Console.Error.WriteLine($"7-Zip failed with exit code {outcome.ExitCode}.");
                PrintTail(outcome);
                RollBack(cleaner, manifestPath);
                return ExitCodes.ArchiveCreationFailed;
            }

            if (outcome.ExitCode == 1)
            {
                Console.Error.WriteLine("7-Zip completed with warnings.");
                encounteredWarnings = true;
            }

            if (options.Verify)
            {
                var verifier = new ArchiveVerifier(runner);
                VerificationResult verification;
                if (password?.NativePrompt == true)
                {
                    Console.Out.WriteLine("7-Zip will now prompt for the archive password to verify.");
                    verification = await verifier.VerifyAsync(
                        options,
                        location.ExecutablePath,
                        options.ArchiveBasePath + ".7z",
                        password,
                        cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    using var verificationStatus = StartStatus("Verifying archive...");
                    verification = await verifier.VerifyAsync(
                        options,
                        location.ExecutablePath,
                        options.ArchiveBasePath + ".7z",
                        password ?? new ResolvedPassword(null, false),
                        cancellationToken).ConfigureAwait(false);
                }

                if (!verification.Success)
                {
                    Console.Error.WriteLine(verification.Details);
                    RollBack(cleaner, manifestPath);
                    return ExitCodes.VerificationFailed;
                }
            }

            if (options.GenerateChecksum)
            {
                string checksumPath;
                using (var checksumStatus = StartStatus("Generating SHA-256 checksum..."))
                {
                    checksumPath = ChecksumGenerator.Generate(options.ArchiveBasePath);
                }

                if (options.Verbose)
                {
                    Console.Out.WriteLine("Checksum: " + checksumPath);
                }
            }

            if (options.SaveManifest)
            {
                var target = options.ArchiveBasePath + ".manifest.txt";
                File.Copy(manifestPath, target, overwrite: true);
                if (options.Verbose)
                {
                    Console.Out.WriteLine("Manifest: " + target);
                }
            }

            if (options.KeepLast is int keepLast)
            {
                var deleted = RetentionManager.Apply(options.DestinationDir, options.ArchivePrefix, keepLast);
                foreach (var file in deleted)
                {
                    Console.Out.WriteLine("Retention removed: " + file);
                }
            }

            Console.Out.WriteLine($"Backup complete: {options.ArchiveFileName}");
            return encounteredWarnings && options.FailOnWarning
                ? ExitCodes.CompletedWithWarnings
                : ExitCodes.Success;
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
            RollBack(cleaner, manifestPath);
            return ExitCodes.CancelledByUser;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine("Backup failed: " + ex.Message);
            RollBack(cleaner, manifestPath);
            return ExitCodes.ArchiveCreationFailed;
        }
        finally
        {
            if (manifestPath is not null)
            {
                TryDelete(manifestPath);
            }

            password?.Secret?.Dispose();
        }
    }

    private ConsoleStatusLine? StartStatus(string phase)
        => ConsoleStatusLine.TryStart(console.IsInteractive, phase);

    private static void PrintScanSummary(BackupOptions options, ScanResult scan)
    {
        Console.Out.WriteLine($"Source:      {options.SourcePath}");
        Console.Out.WriteLine($"Destination: {options.DestinationDir}");
        Console.Out.WriteLine($"Files:       {scan.FileCount:N0} ({SevenZipArgumentBuilder.FormatBytes(scan.TotalBytes)})");
        Console.Out.WriteLine(
            $"Ignore rules: Tier1={scan.Tier1RuleCount}, Tier2={scan.Tier2RuleCount}, scoped .gitignore files={scan.ScopedGitignoreCount}");
        if (scan.EmptyDirectoryCount > 0)
        {
            Console.Out.WriteLine($"Empty dirs:  {scan.EmptyDirectoryCount:N0}");
        }

        if (scan.PrunedDirectoryCount > 0)
        {
            Console.Out.WriteLine($"Pruned dirs: {scan.PrunedDirectoryCount:N0}");
        }

        if (scan.SkippedAccessDeniedCount > 0)
        {
            Console.Out.WriteLine($"Skipped:     {scan.SkippedAccessDeniedCount:N0} inaccessible path(s)");
        }

        if (scan.TopExcludedDirectories.Count > 0)
        {
            var top = scan.TopExcludedDirectories
                .OrderByDescending(kv => kv.Value)
                .Take(5)
                .Select(kv => $"{kv.Key} ({kv.Value})");
            Console.Out.WriteLine("Top excluded: " + string.Join(", ", top));
        }
    }

    private static void PrintTail(ProcessOutcome outcome)
    {
        if (!string.IsNullOrWhiteSpace(outcome.OutputTail))
        {
            Console.Error.WriteLine(outcome.OutputTail.Length > 1200
                ? outcome.OutputTail[^1200..]
                : outcome.OutputTail);
        }

        if (!string.IsNullOrWhiteSpace(outcome.ErrorTail))
        {
            Console.Error.WriteLine(outcome.ErrorTail);
        }
    }

    private static void RollBack(ArtifactCleaner cleaner, string? manifestPath)
    {
        foreach (var file in cleaner.CleanupOnFailure())
        {
            TryDelete(file);
        }

        if (manifestPath is not null)
        {
            TryDelete(manifestPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best effort.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort.
        }
    }
}

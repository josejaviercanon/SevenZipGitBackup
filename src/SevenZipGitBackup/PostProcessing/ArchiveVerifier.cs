using SevenZipGitBackup.Archiving;
using SevenZipGitBackup.Configuration;
using SevenZipGitBackup.Security;

namespace SevenZipGitBackup.PostProcessing;

public sealed record VerificationResult(bool Success, int ExitCode, string Details);

public sealed class ArchiveVerifier(SevenZipProcessRunner runner)
{
    public async Task<VerificationResult> VerifyAsync(
        BackupOptions options,
        string executable,
        string archivePath,
        ResolvedPassword password,
        CancellationToken cancellationToken)
    {
        var verifyPath = ResolveFirstVolume(archivePath);
        var arguments = SevenZipArgumentBuilder.BuildVerifyArguments(options, verifyPath);

        if (password.NativePrompt)
        {
            var native = await runner.RunAsync(
                executable,
                arguments,
                options.SourcePath,
                password: null,
                nativePasswordPrompt: true,
                verifyMode: true,
                cancellationToken,
                priority: options.Priority).ConfigureAwait(false);

            return new VerificationResult(native.ExitCode == 0, native.ExitCode,
                native.ExitCode == 0 ? "Archive verified." : "7-Zip verification failed.");
        }

        var outcome = await runner.RunAsync(
            executable,
            arguments,
            options.SourcePath,
            password.Secret,
            nativePasswordPrompt: false,
            verifyMode: true,
            cancellationToken,
            priority: options.Priority).ConfigureAwait(false);

        var details = outcome.ExitCode == 0
            ? "Archive verified."
            : $"7-Zip verification failed with exit code {outcome.ExitCode}. {Trim(outcome.OutputTail)}";

        return new VerificationResult(outcome.ExitCode == 0, outcome.ExitCode, details);
    }

    public static string ResolveFirstVolume(string archivePath)
    {
        var first = archivePath + ".001";
        return File.Exists(first) ? first : archivePath;
    }

    private static string Trim(string value)
        => value.Length <= 400 ? value : value[^400..];
}

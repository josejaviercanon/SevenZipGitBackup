using SevenZipGitBackup.Cli;
using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Security;

public sealed record ResolvedPassword(SecretBuffer? Secret, bool NativePrompt)
{
    public bool IsAvailable => NativePrompt || Secret is not null;
}

public sealed class PasswordProvider(IInteractiveConsole console)
{
    public Task<ResolvedPassword> ResolveAsync(PasswordSource source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Resolve(source));
    }

    private ResolvedPassword Resolve(PasswordSource source)
    {
        switch (source.Kind)
        {
            case PasswordSourceKind.None:
                return new ResolvedPassword(null, NativePrompt: false);

            case PasswordSourceKind.NativePrompt:
                return new ResolvedPassword(null, NativePrompt: true);

            case PasswordSourceKind.EnvironmentVariable:
            {
                var value = Environment.GetEnvironmentVariable(source.Reference!);
                if (string.IsNullOrEmpty(value))
                {
                    throw new BackupConfigurationException(
                        $"Environment variable '{source.Reference}' is not set or is empty.");
                }

                var secret = SecretBuffer.FromString(value);
                // CWE-214: never let 7z.exe (version probe, archive, verify) inherit the secret via
                // the inherited environment block. The secret now lives only in the zeroed SecretBuffer.
                Environment.SetEnvironmentVariable(source.Reference!, null);
                return new ResolvedPassword(secret, NativePrompt: false);
            }

            case PasswordSourceKind.DpapiFile:
            {
                var path = source.Reference!;
                if (!File.Exists(path))
                {
                    throw new BackupConfigurationException($"DPAPI password file was not found: {path}");
                }

                return new ResolvedPassword(DpapiSecretStore.UnprotectFile(path), NativePrompt: false);
            }

            case PasswordSourceKind.InteractivePrompt:
            {
                if (!console.IsInteractive)
                {
                    throw new BackupConfigurationException("A password prompt was requested but the console is not interactive.");
                }

                while (true)
                {
                    var first = console.ReadSecret("Enter encryption password: ");
                    if (string.IsNullOrEmpty(first))
                    {
                        Console.Out.WriteLine("Password cannot be empty.");
                        continue;
                    }

                    var second = console.ReadSecret("Confirm encryption password: ");
                    if (!string.Equals(first, second, StringComparison.Ordinal))
                    {
                        Console.Out.WriteLine("Passwords do not match. Try again.");
                        continue;
                    }

                    return new ResolvedPassword(SecretBuffer.FromString(first), NativePrompt: false);
                }
            }

            default:
                throw new BackupConfigurationException($"Unsupported password source: {source.Kind}");
        }
    }
}

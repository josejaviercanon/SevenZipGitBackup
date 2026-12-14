using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using SevenZipGitBackup.Cli;
using SevenZipGitBackup.Configuration;
using SevenZipGitBackup.PostProcessing;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class EndToEndSevenZipTests
{
    private const string Password = "e2e-secret";

    [Fact]
    public async Task EncryptedSplitVolumesRoundTripAndHideNames()
    {
        var sevenZip = TestPaths.SevenZipExecutable();
        if (sevenZip is null)
        {
            return; // 7-Zip not installed on this host.
        }

        using var temp = new TempDirectory();
        var source = temp.CreateDirectory("src");
        var destination = temp.CreateDirectory("dest");

        temp.CreateFile("src/App/keep.txt", "keep");
        temp.CreateFile("src/App/src/ünïcode.txt", "unicode");
        temp.CreateFile("src/App/bin/skip.dll", "skip");
        temp.CreateFile("src/App/.vscode/settings.json", "{}");
        temp.CreateFile("src/App/.vscode/launch.json", "{}");
        temp.CreateFile("src/App/.gitignore", ".vscode/*\n!.vscode/settings.json\n");
        File.WriteAllBytes(
            temp.CreateFile("src/App/blob.bin", string.Empty),
            RandomNumberGenerator.GetBytes(2_500_000));

        var rootIgnore = temp.CreateFile("root.gitignore", "node_modules/\n");
        var tier2 = temp.CreateFile("tier2.gitignore", "bin/\n");

        Environment.SetEnvironmentVariable("SZ_E2E_PASS", Password);
        try
        {
            var options = new BackupOptions
            {
                SourcePath = source,
                DestinationDir = destination,
                ArchivePrefix = "E2E",
                ArchiveBasePath = Path.Combine(destination, "E2E"),
                Preset = CompressionPreset.Fast,
                Level = 1,
                DictionarySizeMb = 16,
                WordSize = 32,
                SolidBlockSizeMb = 1024,
                Threads = 2,
                VolumeSizes = ["1m"],
                Encrypt = true,
                HeaderEncryption = true,
                Password = new PasswordSource(PasswordSourceKind.EnvironmentVariable, "SZ_E2E_PASS"),
                RootIgnoreFile = rootIgnore,
                SubfolderIgnoreFile = tier2,
                ScanSubfolderGitignores = true,
                Verify = true,
                GenerateChecksum = true,
                SaveManifest = true
            };

            var exit = await new BackupRunner(new FakeConsole()).RunAsync(options, CancellationToken.None);
            Assert.Equal(0, exit);

            Assert.True(File.Exists(Path.Combine(destination, "E2E.7z.001")));
            Assert.True(File.Exists(Path.Combine(destination, "E2E.sha256")));
            Assert.True(File.Exists(Path.Combine(destination, "E2E.manifest.txt")));
            Assert.True(ChecksumGenerator.Verify(Path.Combine(destination, "E2E"), out var checksumError), checksumError);

            var archive = Path.Combine(destination, "E2E.7z.001");
            var withoutPassword = Run(sevenZip, ["l", archive], feedPassword: null);
            Assert.NotEqual(0, withoutPassword.ExitCode);

            var listing = Run(sevenZip, ["l", "-p" + Password, archive], feedPassword: null);
            Assert.Equal(0, listing.ExitCode);
            Assert.Contains("App\\src\\ünïcode.txt", listing.Output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("skip.dll", listing.Output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("launch.json", listing.Output, StringComparison.OrdinalIgnoreCase);

            var extractDirectory = temp.CreateDirectory("extract");
            var extract = Run(sevenZip, ["x", "-p" + Password, "-o" + extractDirectory, "-y", archive], feedPassword: null);
            Assert.Equal(0, extract.ExitCode);

            var extracted = Directory
                .EnumerateFiles(extractDirectory, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(extractDirectory, p).Replace('/', '\\'))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Assert.Equal(
                ["App\\.gitignore", "App\\.vscode\\settings.json", "App\\blob.bin", "App\\keep.txt", "App\\src\\ünïcode.txt"],
                extracted);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SZ_E2E_PASS", null);
        }
    }

    private static ProcessResult Run(string executable, IReadOnlyList<string> arguments, string? feedPassword)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        if (feedPassword is not null)
        {
            process.StandardInput.WriteLine(feedPassword);
        }

        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(120_000);
        return new ProcessResult(process.ExitCode, output);
    }

    private sealed record ProcessResult(int ExitCode, string Output);
}

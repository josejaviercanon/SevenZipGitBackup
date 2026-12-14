using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace SevenZipGitBackup.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PasswordSecurityCollection
{
    public const string Name = "PasswordSecurity";
}

[Collection(PasswordSecurityCollection.Name)]
public sealed class PasswordWorkflowSecurityTests : IDisposable
{
    private const string CanarySecret = "Canary!Sec_9f4a7c2e \"Space$1\"";
    private const string PasswordVarName = "SZ_TEST_PASSWORD";
    private const string SevenZipPathOption = "--sevenzip-path";
    private const string WrongPassword = "WrongPassword_000";

    private readonly string _root;
    private readonly string _sourceDir;
    private readonly string _outputDir;
    private readonly string _isolatedTemp;

    public PasswordWorkflowSecurityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"szbackup-sec-{Guid.NewGuid():N}");
        _sourceDir = Path.Combine(_root, "repo");
        _outputDir = Path.Combine(_root, "backups");
        _isolatedTemp = Path.Combine(_root, "tmp");

        Directory.CreateDirectory(_sourceDir);
        Directory.CreateDirectory(_outputDir);
        Directory.CreateDirectory(_isolatedTemp);
        File.WriteAllText(Path.Combine(_sourceDir, "confidential.txt"), "Deterministic backup payload v1", Encoding.UTF8);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }

    [Fact]
    public async Task EncryptedWorkflow_NoSecretLeak_AndEncryptionActuallyWorks()
    {
        string? real7z = TestPaths.SevenZipExecutable();
        if (real7z is null)
        {
            return;
        }

        string szbackupExe = TestPaths.SzBackupExecutable();
        string shimExe = TestPaths.ProbeShimExecutable();
        await AssertCliContractAsync(szbackupExe);

        string auditPath = Path.Combine(_root, "probe-audit.log");
        string archivePath = Path.Combine(_outputDir, "encrypted.7z");

        string[] cliArgs =
        [
            "--source", _sourceDir,
            "--destination", _outputDir,
            "--prefix", "encrypted",
            "--encrypt",
            "--password-env", PasswordVarName,
            SevenZipPathOption, shimExe,
            "--verify"
        ];

        ProcessRunResult run = await TestProcess.RunAsync(
            szbackupExe,
            cliArgs,
            _root,
            envOverrides: BaseEnv(real7z, auditPath));

        Assert.Equal(0, run.ExitCode);
        Assert.True(File.Exists(archivePath), "Encrypted archive was not created.");

        SecretLeakAssertions.AssertNotInText(CanarySecret, run.StdOut, "szbackup stdout");
        SecretLeakAssertions.AssertNotInText(CanarySecret, run.StdErr, "szbackup stderr");

        Assert.True(File.Exists(auditPath), "Proxy shim recorded no 7z.exe invocation.");
        string audit = await File.ReadAllTextAsync(auditPath);
        SecretLeakAssertions.AssertNotInText(CanarySecret, audit, "child 7z.exe argv/env");
        SecretLeakAssertions.AssertVerifyArgsOmitPassword(audit, CanarySecret, "szbackup verify");
        SecretLeakAssertions.AssertNotInDirectoryTree(CanarySecret, _root, archivePath);

        ProcessRunResult listNoPass = await TestProcess.RunAsync(
            real7z, ["l", "-slt", archivePath], _root, stdinPayload: "\n");
        Assert.NotEqual(0, listNoPass.ExitCode);
        Assert.DoesNotContain("confidential.txt", listNoPass.StdOut, StringComparison.OrdinalIgnoreCase);

        ProcessRunResult testEmpty = await TestProcess.RunAsync(
            real7z, ["t", archivePath], _root, stdinPayload: "\n");
        Assert.NotEqual(0, testEmpty.ExitCode);

        ProcessRunResult testWrong = await TestProcess.RunAsync(
            real7z, ["t", archivePath], _root, stdinPayload: WrongPassword + "\n");
        Assert.NotEqual(0, testWrong.ExitCode);

        ProcessRunResult testValid = await TestProcess.RunAsync(
            real7z, ["t", archivePath], _root, stdinPayload: CanarySecret + "\n");
        Assert.Equal(0, testValid.ExitCode);
        Assert.Contains("Everything is Ok", testValid.StdOut + testValid.StdErr, StringComparison.OrdinalIgnoreCase);

        string extractDir = Path.Combine(_root, "extracted");
        Directory.CreateDirectory(extractDir);
        ProcessRunResult extract = await TestProcess.RunAsync(
            real7z, ["x", archivePath, "-o" + extractDir], _root, stdinPayload: CanarySecret + "\n");
        Assert.Equal(0, extract.ExitCode);

        string extracted = Directory
            .EnumerateFiles(extractDir, "confidential.txt", SearchOption.AllDirectories)
            .Single();
        byte[] expected = SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(_sourceDir, "confidential.txt")));
        byte[] actual = SHA256.HashData(await File.ReadAllBytesAsync(extracted));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("corrupt-verify", 6)]
    [InlineData("archive-failure", 5)]
    public async Task FailurePaths_WithLoadedSecret_NeverLeakPassword(string scenario, int expectedExitCode)
    {
        string? real7z = TestPaths.SevenZipExecutable();
        if (real7z is null)
        {
            return;
        }

        string szbackupExe = TestPaths.SzBackupExecutable();
        string shimExe = TestPaths.ProbeShimExecutable();
        await AssertCliContractAsync(szbackupExe);

        string auditPath = Path.Combine(_root, "probe-audit.log");
        string[] cliArgs;
        string expectedFirstArg;
        string? exitCodeEnv = null;

        if (scenario == "corrupt-verify")
        {
            string corrupt = await CreateCorruptEncryptedArchiveAsync(szbackupExe, real7z);
            Assert.False(
                File.Exists(Path.Combine(_outputDir, "corrupt.sha256")),
                "corrupt.sha256 must not exist; otherwise exit 6 could be a checksum failure.");

            cliArgs = ["verify", "--archive", corrupt, "--password-env", PasswordVarName, SevenZipPathOption, shimExe];
            expectedFirstArg = "t";
        }
        else
        {
            cliArgs =
            [
                "--source", _sourceDir,
                "--destination", _outputDir,
                "--prefix", "fail",
                "--encrypt",
                "--password-env", PasswordVarName,
                SevenZipPathOption, shimExe,
                "--no-checksum",
                "--no-verify"
            ];
            expectedFirstArg = "a";
            exitCodeEnv = "2";
        }

        ProcessRunResult run = await TestProcess.RunAsync(
            szbackupExe,
            cliArgs,
            _root,
            envOverrides: BaseEnv(real7z, auditPath, exitCodeEnv));

        Assert.Equal(expectedExitCode, run.ExitCode);
        SecretLeakAssertions.AssertNotInText(CanarySecret, run.StdOut, $"{scenario} stdout");
        SecretLeakAssertions.AssertNotInText(CanarySecret, run.StdErr, $"{scenario} stderr");
        Assert.True(File.Exists(auditPath), "Proxy shim recorded no 7z.exe invocation.");

        string audit = await File.ReadAllTextAsync(auditPath);
        SecretLeakAssertions.AssertInvocationPresent(audit, expectedFirstArg);
        SecretLeakAssertions.AssertNotInText(CanarySecret, audit, $"{scenario} child 7z.exe argv/env");
        SecretLeakAssertions.AssertNotInDirectoryTree(CanarySecret, _root);

        if (scenario == "corrupt-verify")
        {
            SecretLeakAssertions.AssertVerifyArgsOmitPassword(audit, CanarySecret, "corrupt-verify");
        }
    }

    private async Task AssertCliContractAsync(string szbackupExe)
    {
        ProcessRunResult help = await TestProcess.RunAsync(szbackupExe, ["--help"], _root);
        Assert.Equal(0, help.ExitCode);
        Assert.Contains(SevenZipPathOption, help.StdOut, StringComparison.Ordinal);
    }

    private Dictionary<string, string?> BaseEnv(string? probeReal7z = null, string? probeAudit = null, string? exitCode = null) => new()
    {
        ["TEMP"] = _isolatedTemp,
        ["TMP"] = _isolatedTemp,
        [PasswordVarName] = CanarySecret,
        ["SZ_PROBE_REAL_7Z"] = probeReal7z,
        ["SZ_PROBE_AUDIT"] = probeAudit,
        ["SZ_PROBE_EXIT_CODE"] = exitCode
    };

    private async Task<string> CreateCorruptEncryptedArchiveAsync(string szbackupExe, string real7z)
    {
        string[] args =
        [
            "--source", _sourceDir,
            "--destination", _outputDir,
            "--prefix", "corrupt",
            "--encrypt",
            "--no-header-encryption",
            "--no-checksum",
            "--no-verify",
            "--password-env", PasswordVarName,
            SevenZipPathOption, real7z
        ];

        ProcessRunResult create = await TestProcess.RunAsync(
            szbackupExe, args, _root, envOverrides: BaseEnv());
        Assert.Equal(0, create.ExitCode);

        string path = Path.Combine(_outputDir, "corrupt.7z");
        Assert.True(File.Exists(path), "corrupt archive was not created.");

        byte[] bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.Length > 32, "Archive too small for 7z start header + data.");
        byte[] signature = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];
        Assert.True(bytes.AsSpan(0, signature.Length).SequenceEqual(signature), "Not a 7z archive.");

        ProcessRunResult correct = await TestProcess.RunAsync(
            real7z, ["t", path], _root, stdinPayload: CanarySecret + "\n");
        string correctOutput = correct.StdOut + "\n" + correct.StdErr;
        Assert.Equal(0, correct.ExitCode);
        Assert.Contains("Enter password", correctOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Everything is Ok", correctOutput, StringComparison.OrdinalIgnoreCase);

        ProcessRunResult wrong = await TestProcess.RunAsync(
            real7z, ["t", path], _root, stdinPayload: WrongPassword + "\n");
        string wrongOutput = wrong.StdOut + "\n" + wrong.StdErr;
        Assert.NotEqual(0, wrong.ExitCode);
        Assert.Contains("Enter password", wrongOutput, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Everything is Ok", wrongOutput, StringComparison.OrdinalIgnoreCase);

        bytes[32] ^= 0xFF;
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }
}

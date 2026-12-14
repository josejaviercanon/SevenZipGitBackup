using SevenZipGitBackup.Archiving;
using SevenZipGitBackup.Security;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class SevenZipProcessRunnerTests
{
    [Fact]
    public async Task AnswersSinglePasswordPromptOverStdin()
    {
        using var temp = new TempDirectory();
        var record = Path.Combine(temp.Path, "stdin.txt");
        using var secret = SecretBuffer.FromString("secret");
        UseStubEnvironment("secret", record);

        try
        {
            var result = await new SevenZipProcessRunner().RunAsync(
                TestPaths.StubExecutable(),
                ["--mode", "single"],
                temp.Path,
                secret,
                nativePasswordPrompt: false,
                verifyMode: false,
                CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(1, result.PromptsAnswered);
            Assert.Equal("secret\n", File.ReadAllText(record).Replace("\r", string.Empty));
        }
        finally
        {
            ClearStubEnvironment();
        }
    }

    [Fact]
    public async Task AnswersBothArchivePrompts()
    {
        using var temp = new TempDirectory();
        using var secret = SecretBuffer.FromString("secret");
        UseStubEnvironment("secret", recordPath: null);

        try
        {
            var result = await new SevenZipProcessRunner().RunAsync(
                TestPaths.StubExecutable(),
                ["--mode", "double"],
                temp.Path,
                secret,
                nativePasswordPrompt: false,
                verifyMode: false,
                CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(2, result.PromptsAnswered);
        }
        finally
        {
            ClearStubEnvironment();
        }
    }

    [Fact]
    public async Task DetectsPromptSplitAcrossWrites()
    {
        using var temp = new TempDirectory();
        using var secret = SecretBuffer.FromString("secret");
        UseStubEnvironment("secret", recordPath: null);

        try
        {
            var result = await new SevenZipProcessRunner().RunAsync(
                TestPaths.StubExecutable(),
                ["--mode", "split"],
                temp.Path,
                secret,
                nativePasswordPrompt: false,
                verifyMode: false,
                CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(1, result.PromptsAnswered);
        }
        finally
        {
            ClearStubEnvironment();
        }
    }

    [Fact]
    public async Task FallbackWritesPasswordWhenPromptIsBuffered()
    {
        using var temp = new TempDirectory();
        using var secret = SecretBuffer.FromString("secret");
        UseStubEnvironment("secret", recordPath: null);

        try
        {
            var result = await new SevenZipProcessRunner().RunAsync(
                TestPaths.StubExecutable(),
                ["--mode", "promptless"],
                temp.Path,
                secret,
                nativePasswordPrompt: false,
                verifyMode: true,
                CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(1, result.PromptsAnswered);
        }
        finally
        {
            ClearStubEnvironment();
        }
    }

    [Fact]
    public async Task CancellationKillsTheProcessTree()
    {
        using var temp = new TempDirectory();
        using var secret = SecretBuffer.FromString("secret");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

        var result = await new SevenZipProcessRunner().RunAsync(
            TestPaths.StubExecutable(),
            ["--mode", "hang"],
            temp.Path,
            secret,
            nativePasswordPrompt: false,
            verifyMode: false,
            cancellation.Token);

        Assert.True(result.WasCancelled);
    }

    private static void UseStubEnvironment(string expected, string? recordPath)
    {
        Environment.SetEnvironmentVariable("STUB_EXPECTED_PASSWORD", expected);
        Environment.SetEnvironmentVariable("STUB_STDIN_FILE", recordPath);
    }

    private static void ClearStubEnvironment()
    {
        Environment.SetEnvironmentVariable("STUB_EXPECTED_PASSWORD", null);
        Environment.SetEnvironmentVariable("STUB_STDIN_FILE", null);
    }
}

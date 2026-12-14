using Xunit;

namespace SevenZipGitBackup.Tests;

[Collection(PasswordSecurityCollection.Name)]
public sealed class SevenZipProbeShimSmokeTests
{
    [Fact]
    public async Task ForwardsVersionBannerAndExitsZero()
    {
        string? real7z = TestPaths.SevenZipExecutable();
        if (real7z is null)
        {
            return;
        }

        using var temp = new TempDirectory();
        string auditPath = Path.Combine(temp.Path, "probe-audit.log");
        string shimExe = TestPaths.ProbeShimExecutable();

        var env = new Dictionary<string, string?>
        {
            ["SZ_PROBE_REAL_7Z"] = real7z,
            ["SZ_PROBE_AUDIT"] = auditPath
        };

        ProcessRunResult result = await TestProcess.RunAsync(shimExe, [], temp.Path, envOverrides: env);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("7-Zip", result.StdOut, StringComparison.Ordinal);
        Assert.True(File.Exists(auditPath));
    }
}

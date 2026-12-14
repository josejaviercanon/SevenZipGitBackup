using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using SevenZipGitBackup.Archiving;
using Xunit;

namespace SevenZipGitBackup.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessCancellationCollection
{
    public const string Name = "ProcessCancellation";
}

[Collection(ProcessCancellationCollection.Name)]
public sealed class SevenZipCancellationTests
{
    private const int HResultSharingViolation = unchecked((int)0x80070020);
    private const int HResultLockViolation = unchecked((int)0x80070021);

    [Fact]
    public async Task Cancel_LiveSevenZipProcess_TerminatesAndReleasesArchiveLockImmediately()
    {
        string? sevenZipPath = TestPaths.SevenZipExecutable();
        if (sevenZipPath is null)
        {
            return;
        }

        using var temp = new TempDirectory();
        (string manifestPath, string archivePath) = PrepareIncompressibleWorkload(temp.Path);

        string[] args =
        [
            "a", "-t7z", "-scsUTF-8", "-sccUTF-8", "-bsp1", "-bso1", "-bse2",
            "-mx=9", "-mmt=1", archivePath, $"-i@{manifestPath}"
        ];

        using var cts = new CancellationTokenSource();
        var runner = new SevenZipProcessRunner();
        int? spawnedPid = null;
        runner.OnProcessStarted = pid => spawnedPid = pid;

        Task<ProcessOutcome> runnerTask = runner.RunAsync(
            sevenZipPath,
            args,
            temp.Path,
            password: null,
            nativePasswordPrompt: false,
            verifyMode: false,
            cts.Token);

        Assert.True(spawnedPid is not null, "OnProcessStarted did not fire.");
        await WaitForArchiveLockAsync(archivePath, runnerTask, TimeSpan.FromSeconds(15));

        using Process pinned = Process.GetProcessById(spawnedPid!.Value);
        try
        {
            Assert.False(pinned.HasExited, "7z.exe exited before cancellation.");
            Assert.True(IsSharingViolation(archivePath), "Expected active NTFS write lock before cancellation.");

            cts.Cancel();

            ProcessOutcome outcome = await runnerTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(outcome.WasCancelled, "Runner did not report cancellation.");
            Assert.True(pinned.HasExited, $"7z.exe (PID {pinned.Id}) still alive after cancellation returned.");

            AssertImmediateExclusiveAccessAndDelete(archivePath);
        }
        finally
        {
            ForceCleanupIfAlive(pinned);
        }
    }

    [Fact]
    public async Task Cancel_ParentChildTree_TerminatesChildSevenZipAndReleasesLock()
    {
        string? sevenZipPath = TestPaths.SevenZipExecutable();
        if (sevenZipPath is null)
        {
            return;
        }

        using var temp = new TempDirectory();
        (string manifestPath, string archivePath) = PrepareIncompressibleWorkload(temp.Path);

        string trampolinePath = Path.Combine(temp.Path, "launch-7z.cmd");
        await File.WriteAllTextAsync(
            trampolinePath,
            $"@echo off\r\n\"{sevenZipPath}\" %*\r\n",
            Encoding.ASCII);

        string cmdPath = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        string[] args =
        [
            "/d", "/c", trampolinePath,
            "a", "-t7z", "-scsUTF-8", "-sccUTF-8", "-bsp1", "-bso1", "-bse2",
            "-mx=9", "-mmt=1", archivePath, $"-i@{manifestPath}"
        ];

        HashSet<int> preExistingPids = SnapshotSevenZipPids();
        using var cts = new CancellationTokenSource();
        var runner = new SevenZipProcessRunner();
        int? spawnedPid = null;
        runner.OnProcessStarted = pid => spawnedPid = pid;

        Task<ProcessOutcome> runnerTask = runner.RunAsync(
            cmdPath,
            args,
            temp.Path,
            password: null,
            nativePasswordPrompt: false,
            verifyMode: false,
            cts.Token);

        await WaitForArchiveLockAsync(archivePath, runnerTask, TimeSpan.FromSeconds(15));

        using Process pinnedCmd = Process.GetProcessById(spawnedPid!.Value);
        try
        {
            cts.Cancel();

            ProcessOutcome outcome = await runnerTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(outcome.WasCancelled, "Runner did not report cancellation.");
            Assert.True(pinnedCmd.HasExited, $"cmd.exe (PID {pinnedCmd.Id}) still alive after cancellation returned.");

            AssertImmediateExclusiveAccessAndDelete(archivePath);
        }
        finally
        {
            ForceCleanupIfAlive(pinnedCmd);
            KillNewSevenZipProcesses(preExistingPids);
        }
    }

    private static (string ManifestPath, string ArchivePath) PrepareIncompressibleWorkload(string workspace)
    {
        string payloadDir = Path.Combine(workspace, "src");
        Directory.CreateDirectory(payloadDir);
        string payloadFile = Path.Combine(payloadDir, "entropy.bin");
        WriteSeededIncompressibleFile(payloadFile, totalBytes: 24 * 1024 * 1024);

        string manifestPath = Path.Combine(workspace, "manifest.txt");
        File.WriteAllText(
            manifestPath,
            "src\\entropy.bin\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        return (manifestPath, Path.Combine(workspace, "partial-output.7z"));
    }

    private static void WriteSeededIncompressibleFile(string path, int totalBytes)
    {
        var rng = new Random(0x5A7B1C);
        byte[] chunk = new byte[1024 * 1024];
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 131_072);

        int remaining = totalBytes;
        while (remaining > 0)
        {
            int count = Math.Min(chunk.Length, remaining);
            rng.NextBytes(chunk.AsSpan(0, count));
            fs.Write(chunk, 0, count);
            remaining -= count;
        }
    }

    private static async Task WaitForArchiveLockAsync(
        string archivePath,
        Task<ProcessOutcome> runnerTask,
        TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        while (!deadline.IsCancellationRequested)
        {
            if (runnerTask.IsCompleted)
            {
                _ = await runnerTask;
                throw new InvalidOperationException(
                    "7z.exe completed before the archive lock latch fired; increase payload size.");
            }

            if (File.Exists(archivePath) && IsSharingViolation(archivePath))
            {
                return;
            }

            try
            {
                await Task.Delay(25, deadline.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        throw new TimeoutException($"Timed out waiting for 7z.exe to lock '{archivePath}'.");
    }

    private static bool IsSharingViolation(string path)
    {
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException ex) when (ex.HResult is HResultSharingViolation or HResultLockViolation)
        {
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private static void AssertImmediateExclusiveAccessAndDelete(string archivePath)
    {
        Assert.True(File.Exists(archivePath), "Expected partial archive artifact on disk.");

        using (var fs = new FileStream(archivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(fs.CanWrite);
        }

        File.Delete(archivePath);
        Assert.False(File.Exists(archivePath));
    }

    private static HashSet<int> SnapshotSevenZipPids()
    {
        var pids = new HashSet<int>();
        foreach (Process process in Process.GetProcessesByName("7z"))
        {
            using (process)
            {
                pids.Add(process.Id);
            }
        }

        return pids;
    }

    private static void KillNewSevenZipProcesses(HashSet<int> preExistingPids)
    {
        foreach (Process process in Process.GetProcessesByName("7z"))
        {
            using (process)
            {
                if (preExistingPids.Contains(process.Id))
                {
                    continue;
                }

                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(2_000);
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (Win32Exception)
                {
                }
            }
        }
    }

    private static void ForceCleanupIfAlive(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(2_000);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
    }
}

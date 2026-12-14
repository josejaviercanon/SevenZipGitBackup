using System.Diagnostics;
using System.Text;
using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Tests;

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "szbackup-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string CreateFile(string relativePath, string contents = "x")
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, contents);
        return full;
    }

    public string CreateDirectory(string relativePath)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(full);
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class FakeConsole : Cli.IInteractiveConsole
{
    private readonly Queue<string> _answers;

    public FakeConsole(bool interactive = false, params string[] answers)
    {
        IsInteractive = interactive;
        _answers = new Queue<string>(answers);
    }

    public bool IsInteractive { get; }
    public List<string> Lines { get; } = [];

    public string? ReadLine(string prompt)
        => _answers.Count > 0 ? _answers.Dequeue() : null;

    public string? ReadSecret(string prompt)
        => _answers.Count > 0 ? _answers.Dequeue() : null;

    public bool Confirm(string prompt, bool defaultValue)
        => _answers.Count > 0 ? bool.Parse(_answers.Dequeue()) : defaultValue;
}

internal static class TestOptions
{
    public static BackupOptions Create(string source, string destination, string prefix = "Test") => new()
    {
        SourcePath = source,
        DestinationDir = destination,
        ArchivePrefix = prefix,
        ArchiveBasePath = Path.Combine(destination, prefix),
        RootIgnoreFile = Path.Combine(AppContext.BaseDirectory, "backup-ignore-folders-root.gitignore"),
        SubfolderIgnoreFile = Path.Combine(AppContext.BaseDirectory, "backup-ignore-inside-subfolders.gitignore"),
        ScanSubfolderGitignores = true,
        Verify = false,
        GenerateChecksum = false
    };
}

internal static class TestPaths
{
    public static string StubExecutable()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SevenZipGitBackup.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new InvalidOperationException("Could not locate the repository root.");
        }

        var stubRoot = Path.Combine(
            directory.FullName,
            "tests",
            "SevenZipGitBackup.TestStub",
            "bin");

        var stub = Directory.Exists(stubRoot)
            ? Directory.EnumerateFiles(stubRoot, "SevenZipGitBackup.TestStub.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault()
            : null;

        return stub ?? throw new InvalidOperationException($"Test stub not found below {stubRoot}");
    }

    public static string? SevenZipExecutable()
    {
        var candidate = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "7-Zip",
            "7z.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    public static string SzBackupExecutable()
    {
        var overridePath = Environment.GetEnvironmentVariable("SZBACKUP_TEST_EXE");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return overridePath;
        }

        return FindNewest("src", "SevenZipGitBackup", "bin", "szbackup.exe");
    }

    public static string ProbeShimExecutable()
    {
        var overridePath = Environment.GetEnvironmentVariable("SZPROBE_TEST_EXE");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return overridePath;
        }

        return FindNewest("tests", "SevenZipProbeShim", "bin", "SevenZipProbeShim.exe");
    }

    private static string FindNewest(params string[] relativeSegments)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SevenZipGitBackup.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new InvalidOperationException("Could not locate the repository root.");
        }

        var fileName = relativeSegments[^1];
        var searchRoot = Path.Combine(
            new[] { directory.FullName }.Concat(relativeSegments[..^1]).ToArray());

        var match = Directory.Exists(searchRoot)
            ? Directory.EnumerateFiles(searchRoot, fileName, SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault()
            : null;

        return match ?? throw new InvalidOperationException($"{fileName} not found below {searchRoot}");
    }
}

internal sealed record ProcessRunResult(int ExitCode, string StdOut, string StdErr);

internal static class TestProcess
{
    public static async Task<ProcessRunResult> RunAsync(
        string fileName,
        string[] args,
        string workingDirectory,
        string? stdinPayload = null,
        Dictionary<string, string?>? envOverrides = null,
        TimeSpan? timeout = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        if (envOverrides is not null)
        {
            foreach ((string key, string? value) in envOverrides)
            {
                if (value is null)
                {
                    psi.Environment.Remove(key);
                }
                else
                {
                    psi.Environment[key] = value;
                }
            }
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {fileName}");

        Task<string> outTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errTask = process.StandardError.ReadToEndAsync();

        if (stdinPayload is not null)
        {
            byte[] payload = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(stdinPayload);
            await process.StandardInput.BaseStream.WriteAsync(payload);
            await process.StandardInput.BaseStream.FlushAsync();
        }

        process.StandardInput.Close();

        try
        {
            await process.WaitForExitAsync().WaitAsync(timeout ?? TimeSpan.FromSeconds(30));
        }
        catch (TimeoutException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best effort.
            }

            throw;
        }

        return new ProcessRunResult(process.ExitCode, await outTask, await errTask);
    }
}

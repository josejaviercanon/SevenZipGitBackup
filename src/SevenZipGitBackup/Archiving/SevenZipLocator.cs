using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SevenZipGitBackup.Archiving;

public sealed class DependencyNotFoundException(string message) : Exception(message);

public sealed record SevenZipLocation(string ExecutablePath, string Version);

public static partial class SevenZipLocator
{
    private const int MinimumMajorVersion = 24;

    public static SevenZipLocation Locate(string? explicitPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            candidates.Add(explicitPath);
        }
        else
        {
            AddRegistryCandidate(candidates);
            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "7-Zip",
                "7z.exe"));
            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "7-Zip",
                "7z.exe"));

            var onPath = FindOnPath("7z.exe");
            if (onPath is not null)
            {
                candidates.Add(onPath);
            }
        }

        foreach (var candidate in candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(candidate))
            {
                var version = ReadVersion(candidate);
                if (version is null)
                {
                    continue;
                }

                var major = ParseMajor(version);
                if (major < MinimumMajorVersion)
                {
                    throw new DependencyNotFoundException(
                        $"7-Zip {version} at '{candidate}' is too old. Version {MinimumMajorVersion}.x or newer is required.");
                }

                return new SevenZipLocation(candidate, version);
            }
        }

        throw new DependencyNotFoundException(
            "7z.exe was not found. Install 7-Zip or pass --sevenzip-path <path to 7z.exe>.");
    }

    private static void AddRegistryCandidate(List<string> candidates)
    {
        try
        {
            foreach (var key in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\7-Zip", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\7-Zip" })
            {
                foreach (var valueName in new[] { "Path64", "Path" })
                {
                    if (Registry.GetValue(key, valueName, null) is string path && !string.IsNullOrWhiteSpace(path))
                    {
                        candidates.Add(Path.Combine(path, "7z.exe"));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Registry probing is best-effort; fall through to the well-known paths.
        }
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim('"'), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }

    private static string? ReadVersion(string executable)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            _ = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(10_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            var match = VersionRegex().Match(output);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static int ParseMajor(string version)
        => int.TryParse(version.Split('.')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major)
            ? major
            : 0;

    [GeneratedRegex(@"7-Zip\s+(\d+(?:\.\d+)+)", RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();
}

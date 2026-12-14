using System.Security.Cryptography;
using System.Text;

namespace SevenZipGitBackup.PostProcessing;

public static class ChecksumGenerator
{
    public static string Generate(string archiveBasePath)
    {
        var files = FindArchiveFiles(archiveBasePath);
        if (files.Count == 0)
        {
            throw new FileNotFoundException("No archive files were found for checksum generation.", archiveBasePath);
        }

        var checksumPath = archiveBasePath + ".sha256";
        var builder = new StringBuilder();
        foreach (var file in files)
        {
            builder.Append(ComputeSha256(file))
                .Append(" *")
                .Append(Path.GetFileName(file))
                .Append('\n');
        }

        File.WriteAllText(checksumPath, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return checksumPath;
    }

    public static bool Verify(string archiveBasePath, out string? error)
    {
        error = null;
        var checksumPath = archiveBasePath + ".sha256";
        if (!File.Exists(checksumPath))
        {
            error = $"Checksum file not found: {checksumPath}";
            return false;
        }

        foreach (var line in File.ReadAllLines(checksumPath))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var separator = line.IndexOf(' ');
            if (separator <= 0)
            {
                error = $"Malformed checksum line: {line}";
                return false;
            }

            var expected = line[..separator];
            var name = line[(separator + 1)..].TrimStart('*').Trim();
            var file = Path.Combine(Path.GetDirectoryName(archiveBasePath)!, name);
            if (!File.Exists(file))
            {
                error = $"Checksummed file is missing: {file}";
                return false;
            }

            var actual = ComputeSha256(file);
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                error = $"SHA-256 mismatch for {name}.";
                return false;
            }
        }

        return true;
    }

    public static IReadOnlyList<string> FindArchiveFiles(string archiveBasePath)
    {
        var files = new List<string>();
        var single = archiveBasePath + ".7z";
        if (File.Exists(single))
        {
            files.Add(single);
        }

        var directory = Path.GetDirectoryName(archiveBasePath);
        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
        {
            var fileName = Path.GetFileName(archiveBasePath) + ".7z.";
            foreach (var candidate in Directory.EnumerateFiles(directory, fileName + "*", SearchOption.TopDirectoryOnly)
                         .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                var suffix = Path.GetExtension(candidate).TrimStart('.');
                if (suffix.Length == 3 && suffix.All(char.IsAsciiDigit))
                {
                    files.Add(candidate);
                }
            }
        }

        return files;
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }
}

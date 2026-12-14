using System.Globalization;
using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Archiving;

/// <summary>Builds deterministic 7-Zip argument lists. The password is never part of the list.</summary>
public static class SevenZipArgumentBuilder
{
    public static IReadOnlyList<string> BuildArchiveArguments(
        BackupOptions options,
        string archivePath,
        string manifestPath)
    {
        ArgumentNullException.ThrowIfNull(options);
        var parameters = CompressionPresets.For(options.Preset);

        var args = new List<string>
        {
            "a",
            "-t7z",
            "-scsUTF-8",
            "-sccUTF-8",
            "-bsp1",
            "-bso1",
            "-bse2",
            $"-mx={options.Level}",
            $"-mmt={options.Threads}"
        };

        if (options.Preset == CompressionPreset.Store)
        {
            args.Add("-ms=off");
        }
        else
        {
            args.Add("-m0=lzma2");
            args.Add($"-md={options.DictionarySizeMb}m");
            args.Add($"-mfb={options.WordSize}");
            args.Add($"-ms={options.SolidBlockSizeMb}m");
        }

        if (parameters.MatchFinderCycles is int cycles)
        {
            args.Add($"-myx={cycles}");
        }

        if (options.Encrypt)
        {
            // Bare -p: the secret arrives on redirected stdin, never on the command line.
            args.Add("-p");
            if (options.HeaderEncryption)
            {
                args.Add("-mhe=on");
            }
        }

        if (options.PreserveTimestamps)
        {
            args.Add("-mtc=on");
            args.Add("-mta=on");
            args.Add("-mtm=on");
        }

        if (options.LockedFiles)
        {
            args.Add("-ssw");
        }

        if (!string.IsNullOrWhiteSpace(options.TempDir))
        {
            args.Add($"-w{options.TempDir}");
        }

        foreach (var volume in options.VolumeSizes)
        {
            args.Add($"-v{volume}");
        }

        args.Add(archivePath);
        args.Add($"-i@{manifestPath}");
        return args;
    }

    public static IReadOnlyList<string> BuildVerifyArguments(BackupOptions options, string archivePath)
    {
        var args = new List<string>
        {
            "t",
            "-scsUTF-8",
            "-sccUTF-8",
            "-bsp1",
            "-bso1",
            "-bse2"
        };

        // 7-Zip 26.x treats bare "-p" on "t" as an empty password and never prompts.
        // Omitting -p makes 7z prompt, and the runner answers over stdin.
        args.Add(archivePath);
        return args;
    }

    public static string DescribeRedacted(IEnumerable<string> args)
        => string.Join(' ', args.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));

    public static string FormatBytes(long bytes)
    {
        string[] suffixes = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var index = 0;
        while (value >= 1024 && index < suffixes.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + suffixes[index];
    }
}

using System.Globalization;
using System.Text;
using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Cli;

public static class CliCommandFormatter
{
    public static string Format(BackupOptions options)
    {
        var builder = new StringBuilder("szbackup backup");
        Append(builder, "--source", options.SourcePath);
        Append(builder, "--destination", options.DestinationDir);
        Append(builder, "--prefix", options.ArchivePrefix);
        Append(builder, "--preset", options.Preset.ToString().ToLowerInvariant());

        foreach (var volume in options.VolumeSizes)
        {
            Append(builder, "--volume-size", volume);
        }

        if (options.Encrypt)
        {
            builder.Append(" --encrypt");
            builder.Append(" --password-env BACKUP_7Z_PASS");
        }
        else
        {
            builder.Append(" --no-encrypt");
        }

        if (!options.HeaderEncryption && options.Encrypt)
        {
            builder.Append(" --no-header-encryption");
        }

        Append(builder, "--suffix", options.ArchiveSuffix switch
        {
            ArchiveSuffixMode.Compact => "compact",
            ArchiveSuffixMode.Iso => "iso",
            _ => "none"
        });

        if (!options.Verify)
        {
            builder.Append(" --no-verify");
        }

        if (!options.GenerateChecksum)
        {
            builder.Append(" --no-checksum");
        }

        if (options.KeepLast is int keepLast)
        {
            Append(builder, "--keep-last", keepLast.ToString(CultureInfo.InvariantCulture));
        }

        if (options.SaveManifest)
        {
            builder.Append(" --save-manifest");
        }

        if (options.DryRun)
        {
            builder.Append(" --dry-run");
        }

        if (options.Verbose)
        {
            builder.Append(" --verbose");
        }

        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string flag, string value)
        => builder.Append(' ').Append(flag).Append(' ').Append(Quote(value));

    private static string Quote(string value)
        => value.Contains(' ') || value.Contains('"') ? "\"" + value.Replace("\"", "\\\"") + "\"" : value;
}

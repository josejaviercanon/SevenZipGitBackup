using System.Text.RegularExpressions;

namespace SevenZipGitBackup.PostProcessing;

/// <summary>Atomic backup-set rotation. A set is the .7z (or .7z.001..N) plus its sidecars.</summary>
public static partial class RetentionManager
{
    public static IReadOnlyList<string> Apply(string destinationDir, string archivePrefix, int keepLast)
    {
        if (keepLast < 1 || !Directory.Exists(destinationDir))
        {
            return [];
        }

        var sets = new Dictionary<string, SetInfo>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(destinationDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            var match = SetRegex(archivePrefix).Match(name);
            if (!match.Success)
            {
                continue;
            }

            var stamp = match.Groups["stamp"].Value;
            if (!sets.TryGetValue(stamp, out var info))
            {
                info = new SetInfo(stamp, []);
                sets[stamp] = info;
            }

            info.Files.Add(file);
            if (File.GetLastWriteTimeUtc(file) > info.LastWriteUtc)
            {
                info.LastWriteUtc = File.GetLastWriteTimeUtc(file);
            }
        }

        var ordered = sets.Values
            .OrderByDescending(s => s.Stamp, StringComparer.Ordinal)
            .ThenByDescending(s => s.LastWriteUtc)
            .ToList();

        var deleted = new List<string>();
        foreach (var set in ordered.Skip(keepLast))
        {
            foreach (var file in set.Files)
            {
                try
                {
                    File.Delete(file);
                    deleted.Add(file);
                }
                catch (IOException)
                {
                    // A locked file is left in place; the next run retries.
                }
                catch (UnauthorizedAccessException)
                {
                    // Same.
                }
            }
        }

        return deleted;
    }

    private static Regex SetRegex(string archivePrefix)
        => new(
            "^" + Regex.Escape(archivePrefix) + "(?<stamp>[^.]*)\\.(?:7z(?:\\.\\d{3})?|sha256|manifest\\.txt)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed class SetInfo(string stamp, List<string> files)
    {
        public string Stamp { get; } = stamp;
        public List<string> Files { get; } = files;
        public DateTime LastWriteUtc { get; set; } = DateTime.MinValue;
    }
}

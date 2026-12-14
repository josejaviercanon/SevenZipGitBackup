using System.Text.RegularExpressions;

namespace SevenZipGitBackup.Archiving;

public static partial class ArchiveNaming
{
    /// <summary>Strips ".7z" or ".7z.NNN" from an archive path, leaving the base used for sidecars.</summary>
    public static string BasePathForArchive(string archivePath)
    {
        var match = VolumeSuffixRegex().Match(archivePath);
        return match.Success ? archivePath[..match.Index] : archivePath;
    }

    [GeneratedRegex(@"\.7z(\.\d{3})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VolumeSuffixRegex();
}

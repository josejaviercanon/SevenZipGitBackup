using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Cli;

public static class VolumeSizeParser
{
    public static IReadOnlyList<VolumeSize> ParseMany(IEnumerable<string> tokens, bool allowTiny)
    {
        var result = new List<VolumeSize>();
        foreach (var token in tokens)
        {
            if (!VolumeSize.TryParse(token, allowTiny, out var size, out var error))
            {
                throw new BackupConfigurationException(error ?? $"Invalid volume size '{token}'.");
            }

            result.Add(size);
        }

        return result;
    }
}

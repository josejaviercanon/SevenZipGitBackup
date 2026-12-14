namespace SevenZipGitBackup.Configuration;

public sealed record CompressionParameters(
    int Level,
    int DictionarySizeMb,
    int FastBytes,
    int SolidBlockSizeMb,
    bool Solid,
    int? MatchFinderCycles);

public static class CompressionPresets
{
    public static CompressionParameters For(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Store => new(0, 0, 0, 0, false, null),
        CompressionPreset.Fast => new(3, 16, 32, 1024, true, null),
        CompressionPreset.Balanced => new(5, 32, 64, 2048, true, null),
        CompressionPreset.Max => new(7, 64, 128, 4096, true, 7),
        CompressionPreset.Ultra => new(9, 128, 273, 4096, true, 9),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null)
    };

    public static bool TryParse(string value, out CompressionPreset preset)
    {
        preset = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return Enum.TryParse(value, ignoreCase: true, out preset);
    }
}

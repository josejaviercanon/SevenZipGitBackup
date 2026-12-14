using System.Globalization;
using System.Text.RegularExpressions;

namespace SevenZipGitBackup.Configuration;

public readonly partial record struct VolumeSize(string Token, long Bytes)
{
    private const long MinimumBytes = 1024L * 1024L;

    public override string ToString() => Token;

    public static bool TryParse(string token, bool allowTiny, out VolumeSize size, out string? error)
    {
        size = default;
        error = null;

        var match = VolumeRegex().Match(token ?? "");
        if (!match.Success)
        {
            error = $"Invalid volume size '{token}'. Expected a number followed by b, k, m or g (for example 700m or 4g).";
            return false;
        }

        var number = long.Parse(match.Groups["num"].Value, CultureInfo.InvariantCulture);
        var multiplier = char.ToLowerInvariant(match.Groups["unit"].Value[0]) switch
        {
            'b' => 1L,
            'k' => 1024L,
            'm' => 1024L * 1024L,
            'g' => 1024L * 1024L * 1024L,
            _ => 0L
        };

        try
        {
            var bytes = checked(number * multiplier);
            if (!allowTiny && bytes < MinimumBytes)
            {
                error = $"Volume size '{token}' is below the 1 MB minimum. Use --allow-tiny-volumes to override.";
                return false;
            }

            size = new VolumeSize(token!, bytes);
            return true;
        }
        catch (OverflowException)
        {
            error = $"Volume size '{token}' is too large.";
            return false;
        }
    }

    [GeneratedRegex("^(?<num>[1-9]\\d*)(?<unit>[bkmgBKMG])$", RegexOptions.CultureInvariant)]
    private static partial Regex VolumeRegex();
}

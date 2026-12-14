using System.Text.RegularExpressions;

namespace SevenZipGitBackup.PostProcessing;

/// <summary>Tracks files that existed before a run so failures only delete artifacts of this run.</summary>
public sealed class ArtifactCleaner(string archiveBasePath)
{
    private readonly HashSet<string> _preExisting = new(StringComparer.OrdinalIgnoreCase);

    public void Snapshot()
    {
        _preExisting.Clear();
        foreach (var file in EnumerateSetFiles())
        {
            _preExisting.Add(file);
        }
    }

    public IReadOnlyList<string> DeleteExistingSet()
    {
        var deleted = new List<string>();
        foreach (var file in EnumerateSetFiles())
        {
            try
            {
                File.Delete(file);
                deleted.Add(file);
            }
            catch (IOException)
            {
                // Leave locked files for retention/next run.
            }
            catch (UnauthorizedAccessException)
            {
                // Same.
            }
        }

        return deleted;
    }

    public IReadOnlyList<string> CleanupOnFailure()
    {
        var deleted = new List<string>();
        foreach (var file in EnumerateSetFiles())
        {
            if (_preExisting.Contains(file))
            {
                continue;
            }

            try
            {
                File.Delete(file);
                deleted.Add(file);
            }
            catch (IOException)
            {
                // Best effort during rollback.
            }
            catch (UnauthorizedAccessException)
            {
                // Best effort during rollback.
            }
        }

        return deleted;
    }

    public bool HasExistingSet() => EnumerateSetFiles().Any();

    public IReadOnlyList<string> ListExistingSet() => EnumerateSetFiles().ToList();

    private IEnumerable<string> EnumerateSetFiles()
    {
        var directory = Path.GetDirectoryName(archiveBasePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            yield break;
        }

        var pattern = new Regex(
            "^" + Regex.Escape(Path.GetFileName(archiveBasePath)) + "\\.(?:7z(?:\\.\\d{3})?|sha256|manifest\\.txt)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
        {
            if (pattern.IsMatch(Path.GetFileName(file)))
            {
                yield return file;
            }
        }
    }
}

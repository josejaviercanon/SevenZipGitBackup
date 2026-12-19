using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.IgnoreEngine;

public sealed class FileSystemScanner
{
    private static readonly HashSet<string> SystemRootArtifacts = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN",
        "System Volume Information",
        "Recovery",
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "DumpStack.log.tmp"
    };

    private readonly List<string> _included = [];
    private readonly List<string> _warnings = [];
    private readonly Dictionary<string, int> _topExcluded = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _visitedLinks = new(StringComparer.OrdinalIgnoreCase);

    private BackupOptions _options = null!;
    private ThreeTierIgnoreEvaluator _evaluator = null!;
    private string _sourceRoot = "";
    private string? _destinationPrefix;
    private string? _tempPrefix;
    private bool _sourceIsDriveRoot;
    private long _totalBytes;
    private int _accessDenied;
    private int _reparseSkipped;
    private int _pruned;
    private int _scopedGitignoreCount;
    private Action<ScanProgress>? _progress;
    private long _progressIntervalTicks;
    private long _lastProgressTimestamp;
    private int _directoriesScanned;
    private int _includedFileCount;

    public ScanResult Scan(
        BackupOptions options,
        CancellationToken cancellationToken,
        Action<ScanProgress>? progress = null,
        TimeSpan? progressInterval = null)
    {
        _options = options;
        _progress = progress;
        var interval = progressInterval ?? TimeSpan.FromSeconds(1);
        _progressIntervalTicks = Math.Max(0, (long)(interval.TotalSeconds * Stopwatch.Frequency));
        _lastProgressTimestamp = Stopwatch.GetTimestamp();
        _directoriesScanned = 0;
        _includedFileCount = 0;
        _sourceRoot = Path.GetFullPath(options.SourcePath);
        _sourceIsDriveRoot = string.Equals(
            Path.TrimEndingDirectorySeparator(_sourceRoot),
            Path.TrimEndingDirectorySeparator(Path.GetPathRoot(_sourceRoot) ?? _sourceRoot),
            StringComparison.OrdinalIgnoreCase);

        _destinationPrefix = PathInsideSource(options.DestinationDir)
            ? EnsureTrailingSeparator(Path.GetFullPath(options.DestinationDir))
            : null;
        _tempPrefix = options.TempDir is not null && PathInsideSource(options.TempDir)
            ? EnsureTrailingSeparator(Path.GetFullPath(options.TempDir))
            : null;

        var tier1 = GitignoreLoader.LoadTier1(options.RootIgnoreFile, options.RootGitignoreStandardMode);
        var tier2 = GitignoreLoader.LoadTier2(options.SubfolderIgnoreFile);
        _warnings.AddRange(tier1.Warnings);
        _warnings.AddRange(tier2.Warnings);
        _evaluator = new ThreeTierIgnoreEvaluator(tier1.Rules, tier2.Rules, options.SubfolderGitignoreAllRules);

        VisitDirectory(_sourceRoot, string.Empty, isRoot: true, directoryIgnored: false, cancellationToken);
        ReportProgress(force: true);

        return new ScanResult(
            _included,
            _totalBytes,
            _accessDenied,
            _reparseSkipped,
            _pruned,
            tier1.Rules.Count,
            tier2.Rules.Count,
            _scopedGitignoreCount,
            _warnings,
            new Dictionary<string, int>(_topExcluded));
    }

    public static string WriteManifest(ScanResult result)
    {
        var path = Path.Combine(Path.GetTempPath(), $"szbackup_manifest_{Guid.NewGuid():N}.txt");
        WriteManifest(result, path);
        return path;
    }

    public static void WriteManifest(ScanResult result, string path)
    {
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach (var relativePath in result.IncludedRelativePaths)
        {
            writer.WriteLine(relativePath);
        }
    }

    private int VisitDirectory(
        string fullDirectory,
        string relativeDirectory,
        bool isRoot,
        bool directoryIgnored,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _directoriesScanned++;
        ReportProgress();

        var pushedScope = false;
        if (_options.ScanSubfolderGitignores)
        {
            var gitignore = Path.Combine(fullDirectory, ".gitignore");
            if (File.Exists(gitignore))
            {
                var scoped = GitignoreLoader.LoadScoped(gitignore);
                _warnings.AddRange(scoped.Warnings);
                _evaluator.PushScope(relativeDirectory, scoped.Rules);
                pushedScope = true;
                _scopedGitignoreCount++;
            }
        }

        try
        {
            var entries = Enumerate(fullDirectory);
            var includedCount = 0;

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var relative = relativeDirectory.Length == 0
                    ? entry.Name
                    : relativeDirectory + "/" + entry.Name;
                var relativeLower = relative.ToLowerInvariant();
                var fullPath = Path.Combine(fullDirectory, entry.Name);

                if (ShouldSkipByLocation(fullPath))
                {
                    continue;
                }

                if (isRoot && !_options.IncludeSystemFiles && SystemRootArtifacts.Contains(entry.Name))
                {
                    CountExcluded(relative);
                    continue;
                }

                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (!_options.FollowSymlinks)
                    {
                        _reparseSkipped++;
                        continue;
                    }

                    if (entry.IsDirectory)
                    {
                        var target = SafeResolveTarget(fullPath);
                        if (target is null || !_visitedLinks.Add(target))
                        {
                            _reparseSkipped++;
                            continue;
                        }
                    }
                }

                if (entry.IsDirectory)
                {
                    var ignored = _evaluator.IsIgnored(relativeLower, isDirectory: true);
                    if (ignored)
                    {
                        var negationPossible = _evaluator.MayContainNegatedDescendant(relativeLower, GetChildNames(fullPath));
                        if (!negationPossible)
                        {
                            _pruned++;
                            CountExcluded(relative);
                            continue;
                        }
                    }

                    includedCount += VisitDirectory(fullPath, relative, isRoot: false, ignored, cancellationToken);
                    continue;
                }

                if (_evaluator.IsIgnored(relativeLower, isDirectory: false))
                {
                    continue;
                }

                _included.Add(relative.Replace('/', '\\'));
                _includedFileCount++;
                _totalBytes += entry.Length;
                ReportProgress();
                includedCount++;
            }

            if (_options.IncludeEmptyDirs && !isRoot && !directoryIgnored && includedCount == 0)
            {
                _included.Add(relativeDirectory.Replace('/', '\\') + "\\");
            }

            return includedCount;
        }
        catch (UnauthorizedAccessException ex)
        {
            _accessDenied++;
            _warnings.Add($"Access denied: {fullDirectory} ({ex.Message})");
            return 0;
        }
        catch (IOException ex)
        {
            _accessDenied++;
            _warnings.Add($"I/O error while scanning {fullDirectory}: {ex.Message}");
            return 0;
        }
        finally
        {
            if (pushedScope)
            {
                _evaluator.PopScope();
            }
        }
    }

    private static List<EntryInfo> Enumerate(string directory)
    {
        var result = new List<EntryInfo>();
        var enumerable = new FileSystemEnumerable<EntryInfo>(
            directory,
            (ref FileSystemEntry entry) => new EntryInfo(
                entry.FileName.ToString(),
                entry.IsDirectory,
                entry.Attributes,
                entry.IsDirectory ? 0 : entry.Length),
            new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                AttributesToSkip = 0,
                ReturnSpecialDirectories = false
            });

        foreach (var entry in enumerable)
        {
            result.Add(entry);
        }

        return result;
    }

    private static string[] GetChildNames(string directory)
    {
        try
        {
            return Enumerate(directory)
                .Select(e => e.Name.ToLowerInvariant())
                .ToArray();
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
        catch (IOException)
        {
            return [];
        }
    }

    private bool PathInsideSource(string path)
    {
        var full = EnsureTrailingSeparator(Path.GetFullPath(path));
        var root = EnsureTrailingSeparator(_sourceRoot);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private bool ShouldSkipByLocation(string fullPath)
    {
        var candidate = EnsureTrailingSeparator(Path.GetFullPath(fullPath));
        if (_destinationPrefix is not null && candidate.StartsWith(_destinationPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return _tempPrefix is not null && candidate.StartsWith(_tempPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private void CountExcluded(string relative)
    {
        var top = relative.Split('/', 2)[0];
        _topExcluded[top] = _topExcluded.GetValueOrDefault(top) + 1;
    }

    private void ReportProgress(bool force = false)
    {
        if (_progress is null)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (!force && now - _lastProgressTimestamp < _progressIntervalTicks)
        {
            return;
        }

        _lastProgressTimestamp = now;
        _progress(new ScanProgress(_includedFileCount, _totalBytes, _directoriesScanned));
    }

    private static string? SafeResolveTarget(string path)
    {
        try
        {
            var target = new DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true);
            return target?.FullName;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string EnsureTrailingSeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private sealed record EntryInfo(string Name, bool IsDirectory, FileAttributes Attributes, long Length);
}

namespace SevenZipGitBackup.IgnoreEngine;

public sealed record ScanResult(
    IReadOnlyList<string> IncludedRelativePaths,
    long TotalBytes,
    int SkippedAccessDeniedCount,
    int SkippedReparsePointCount,
    int PrunedDirectoryCount,
    int Tier1RuleCount,
    int Tier2RuleCount,
    int ScopedGitignoreCount,
    IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, int> TopExcludedDirectories)
{
    public int FileCount => IncludedRelativePaths.Count(p => !p.EndsWith('\\'));

    public int EmptyDirectoryCount => IncludedRelativePaths.Count - FileCount;
}

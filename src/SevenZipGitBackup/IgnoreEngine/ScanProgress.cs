namespace SevenZipGitBackup.IgnoreEngine;

public readonly record struct ScanProgress(int FilesScanned, long BytesScanned, int DirectoriesScanned);

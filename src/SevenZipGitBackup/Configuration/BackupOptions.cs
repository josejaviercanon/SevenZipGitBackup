namespace SevenZipGitBackup.Configuration;

public sealed record BackupOptions
{
    public required string SourcePath { get; init; }
    public required string DestinationDir { get; init; }
    public required string ArchivePrefix { get; init; }
    public required string ArchiveBasePath { get; init; }

    public CompressionPreset Preset { get; init; } = CompressionPreset.Balanced;
    public int Level { get; init; }
    public int DictionarySizeMb { get; init; }
    public int WordSize { get; init; }
    public int SolidBlockSizeMb { get; init; }
    public int Threads { get; init; }
    public IReadOnlyList<string> VolumeSizes { get; init; } = [];

    public bool Encrypt { get; init; }
    public bool HeaderEncryption { get; init; } = true;
    public PasswordSource Password { get; init; } = PasswordSource.None;

    public string RootIgnoreFile { get; init; } = "";
    public string SubfolderIgnoreFile { get; init; } = "";
    public bool RootGitignoreStandardMode { get; init; }
    public bool ScanSubfolderGitignores { get; init; } = true;
    public bool SubfolderGitignoreAllRules { get; init; }

    public bool Verify { get; init; } = true;
    public bool GenerateChecksum { get; init; } = true;
    public int? KeepLast { get; init; }
    public bool SaveManifest { get; init; }
    public ProcessPriority Priority { get; init; } = ProcessPriority.BelowNormal;
    public bool PreserveTimestamps { get; init; } = true;
    public bool LockedFiles { get; init; } = true;

    public bool IncludeSystemFiles { get; init; }
    public bool FollowSymlinks { get; init; }
    public bool IncludeEmptyDirs { get; init; }
    public bool AllowTinyVolumes { get; init; }
    public bool AllowHighMemory { get; init; }

    public ArchiveSuffixMode ArchiveSuffix { get; init; }
    public string? TempDir { get; init; }
    public string? SevenZipPath { get; init; }

    public bool DryRun { get; init; }
    public bool FailOnWarning { get; init; }
    public bool NonInteractive { get; init; }
    public bool Verbose { get; init; }

    public string ArchiveFileName => Path.GetFileName(ArchiveBasePath) + ".7z";
}

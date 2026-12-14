using SevenZipGitBackup.Configuration;

namespace SevenZipGitBackup.Cli;

/// <summary>Nullable values captured from the command line. Null means "not supplied".</summary>
public sealed record BackupCliOverrides
{
    public string? Source { get; init; }
    public string? Destination { get; init; }
    public string? Prefix { get; init; }
    public string? Preset { get; init; }
    public IReadOnlyList<string> VolumeSizes { get; init; } = [];
    public int? Level { get; init; }
    public int? DictionarySizeMb { get; init; }
    public int? WordSize { get; init; }
    public int? SolidBlockSizeMb { get; init; }
    public int? Threads { get; init; }

    public bool? Encrypt { get; init; }
    public bool? HeaderEncryption { get; init; }
    public string? PasswordEnv { get; init; }
    public string? PasswordDpapiFile { get; init; }
    public bool NativePasswordPrompt { get; init; }

    public string? RootIgnoreFile { get; init; }
    public string? SubfolderIgnoreFile { get; init; }
    public bool? RootGitignoreStandardMode { get; init; }
    public bool? ScanSubfolderGitignores { get; init; }
    public bool? SubfolderGitignoreAllRules { get; init; }

    public bool? Verify { get; init; }
    public bool? Checksum { get; init; }
    public int? KeepLast { get; init; }
    public bool? SaveManifest { get; init; }
    public ProcessPriority? Priority { get; init; }
    public bool? PreserveTimestamps { get; init; }
    public bool? LockedFiles { get; init; }

    public bool? IncludeSystemFiles { get; init; }
    public bool? FollowSymlinks { get; init; }
    public bool? IncludeEmptyDirs { get; init; }
    public bool? AllowTinyVolumes { get; init; }
    public bool? AllowHighMemory { get; init; }
    public string? Suffix { get; init; }

    public string? TempDir { get; init; }
    public string? SevenZipPath { get; init; }
    public bool DryRun { get; init; }
    public bool FailOnWarning { get; init; }
    public bool NonInteractive { get; init; }
    public bool Verbose { get; init; }
    public bool ZeroArguments { get; init; }
}

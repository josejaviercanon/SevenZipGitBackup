using System.Text.Json;
using System.Text.Json.Serialization;

namespace SevenZipGitBackup.Configuration;

/// <summary>JSON profile DTO. Every property is optional so CLI values can override it.</summary>
public sealed class BackupProfile
{
    public string? SourcePath { get; set; }
    public string? DestinationDir { get; set; }
    public string? ArchivePrefix { get; set; }
    public CompressionPreset? CompressionPreset { get; set; }
    public List<string>? VolumeSizes { get; set; }
    public bool? Encrypt { get; set; }
    public bool? HeaderEncryption { get; set; }
    public string? PasswordEnv { get; set; }
    public string? PasswordDpapiFile { get; set; }
    public string? RootIgnoreFile { get; set; }
    public string? SubfolderIgnoreFile { get; set; }
    public bool? RootGitignoreStandardMode { get; set; }
    public bool? ScanSubfolderGitignores { get; set; }
    public bool? SubfolderGitignoreAllRules { get; set; }
    public bool? Verify { get; set; }
    public bool? GenerateChecksum { get; set; }
    public int? KeepLast { get; set; }
    public bool? SaveManifest { get; set; }
    public ProcessPriority? ProcessPriority { get; set; }
    public bool? PreserveTimestamps { get; set; }
    public bool? LockedFiles { get; set; }
    public bool? IncludeSystemFiles { get; set; }
    public bool? FollowSymlinks { get; set; }
    public bool? IncludeEmptyDirs { get; set; }
    public bool? AllowTinyVolumes { get; set; }
    public bool? AllowHighMemory { get; set; }
    public ArchiveSuffixMode? ArchiveSuffix { get; set; }
    public int? Level { get; set; }
    public int? DictionarySizeMb { get; set; }
    public int? WordSize { get; set; }
    public int? SolidBlockSizeMb { get; set; }
    public int? Threads { get; set; }
    public string? TempDir { get; set; }
    public string? SevenZipPath { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true,
    WriteIndented = true)]
[JsonSerializable(typeof(BackupProfile))]
public sealed partial class BackupJsonContext : JsonSerializerContext;

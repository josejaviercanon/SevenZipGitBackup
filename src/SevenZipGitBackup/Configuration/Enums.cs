namespace SevenZipGitBackup.Configuration;

public enum CompressionPreset
{
    Store,
    Fast,
    Balanced,
    Max,
    Ultra
}

public enum ProcessPriority
{
    Idle,
    BelowNormal,
    Normal,
    High
}

public enum ArchiveSuffixMode
{
    None,
    Compact,
    Iso
}

public enum PasswordSourceKind
{
    None,
    EnvironmentVariable,
    DpapiFile,
    NativePrompt,
    InteractivePrompt
}

public sealed record PasswordSource(PasswordSourceKind Kind, string? Reference = null)
{
    public static readonly PasswordSource None = new(PasswordSourceKind.None);
}

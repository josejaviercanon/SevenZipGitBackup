namespace SevenZipGitBackup.Cli;

public static class ExitCodes
{
    public const int Success = 0;
    public const int CompletedWithWarnings = 1;
    public const int InvalidConfiguration = 2;
    public const int DependencyNotFound = 3;
    public const int EmptyBackupSet = 4;
    public const int ArchiveCreationFailed = 5;
    public const int VerificationFailed = 6;
    public const int CancelledByUser = 130;
}

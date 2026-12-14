using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace SevenZipGitBackup.Security;

/// <summary>Windows DPAPI storage scoped to the current user.</summary>
public static class DpapiSecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SevenZipGitBackup/v1");

    public static void ProtectFile(string outputPath, SecretBuffer secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(secret);

        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var plain = secret.ToUtf8Bytes();
        try
        {
            var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(outputPath, encrypted);
            RestrictToCurrentUser(outputPath);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public static SecretBuffer UnprotectFile(string inputPath)
    {
        var encrypted = File.ReadAllBytes(inputPath);
        var plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
        try
        {
            return SecretBuffer.FromString(Encoding.UTF8.GetString(plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static void RestrictToCurrentUser(string path)
    {
        try
        {
            var fileInfo = new FileInfo(path);
            var security = fileInfo.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not null)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
            }

            fileInfo.SetAccessControl(security);
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine($"Warning: could not tighten NTFS ACLs on '{path}': {ex.Message}");
        }
        catch (PlatformNotSupportedException ex)
        {
            Console.Error.WriteLine($"Warning: NTFS ACLs are not supported here: {ex.Message}");
        }
    }
}

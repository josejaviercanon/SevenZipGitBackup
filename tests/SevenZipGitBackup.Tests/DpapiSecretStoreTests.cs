using SevenZipGitBackup.Security;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class DpapiSecretStoreTests
{
    [Fact]
    public void ProtectAndUnprotectRoundTrip()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "secret.dpapi");
        using (var secret = SecretBuffer.FromString("correct horse battery staple"))
        {
            DpapiSecretStore.ProtectFile(path, secret);
        }

        using var restored = DpapiSecretStore.UnprotectFile(path);
        Assert.Equal("correct horse battery staple", restored.Characters.ToString());
    }
}

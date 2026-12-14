using SevenZipGitBackup.Security;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class SecretBufferZeroizationTests
{
    [Fact]
    public void Dispose_ZeroesBackingCharacters()
    {
        const string secret = "Canary!Sec_9f4a7c2e \"Space$1\"";
        var buffer = SecretBuffer.FromString(secret);

        ReadOnlySpan<char> view = buffer.Characters;
        Assert.Equal(secret, new string(view));

        buffer.Dispose();

        Assert.True(buffer.Characters.IsEmpty);
        Assert.True(view.IndexOfAnyExcept('\0') < 0, "Backing character array was not zeroed.");
    }
}
